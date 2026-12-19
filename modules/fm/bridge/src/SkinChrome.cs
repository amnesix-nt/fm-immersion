extern alias UnityCore;
using System;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// Skin FM Immersion, couche « habillage » (0.10.0, avec le réglage SkinEnJeu) : donne aux écrans de FM27 eux-mêmes
// l'allure « Jour de match ». La palette (SkinPalette) ne change que les couleurs des feuilles de style ; ici on
// retouche l'interface du jeu là où elle est construite, en mémoire, par des styles posés sur ses éléments :
// - barres du haut : le dégradé aux couleurs du club est retiré, fond presque noir, filet ambre sous le menu ;
// - fond des écrans : l'image du jeu est masquée, fond bleu nuit uni ;
// - tuiles (blocs de tous les écrans) : panneau bleu nuit à angles vifs, liseré ambre en tête.
// Les éléments sont retrouvés par leur nom dans l'arbre du jeu (relevé du 19/12/2026). Aucun fichier du jeu n'est
// modifié et rien n'est envoyé au jeu ; relancer FM27 sans SkinEnJeu remet tout. Création originale de FM Immersion.
public class SkinChrome : MonoBehaviour
{
    public SkinChrome(IntPtr p) : base(p) { }

    const string Done = "fmi-habille";
    static readonly Color Tile = new(0.067f, 0.118f, 0.2f, 0.94f);

    bool _stopped;
    int _errors, _tiles;
    float _next;

    void Update()
    {
        if (_stopped || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 1f;
        try
        {
            var root = GameUi.Root();
            if (root == null) return;
            Bars(root);
            Survey(root);
            foreach (var zone in new[] { "MenuBody", "ReportBody", "CardBody", "MenuBodyMatch" })
            {
                var z = GameUi.Child(root, zone);
                if (z != null) Tiles(z, 0);
            }
        }
        catch (Exception e) { Fail(e); }
    }

    void Bars(VisualElement root)
    {
        var title = GameUi.Child(root, "MenuTitle");
        var nav = title == null ? null : GameUi.Find(title, "MainNav", 0);
        if (nav != null && !nav.ClassListContains(Done))
        {
            nav.AddToClassList(Done);
            var g = GameUi.Child(nav, "Gradients");
            if (g != null) g.style.display = DisplayStyle.None;
            nav.style.backgroundColor = Affiche.Bar;
            nav.style.borderBottomWidth = 2;
            nav.style.borderBottomColor = Affiche.Amber;
            Plugin.Log.LogInfo("Skin FM Immersion : barre du menu habillée.");
        }
        var second = title == null ? null : GameUi.Find(title, "SecondaryNavigationBar", 0);
        if (second != null && !second.ClassListContains(Done))
        {
            second.AddToClassList(Done);
            var g = GameUi.Find(second, "EntityGradient", 0);
            if (g != null) g.style.display = DisplayStyle.None;
            second.style.backgroundColor = Affiche.Night;
            second.style.borderBottomWidth = 1;
            second.style.borderBottomColor = Affiche.Line;
        }
        var back = GameUi.Child(root, "Background");
        if (back != null && !back.ClassListContains(Done))
        {
            back.AddToClassList(Done);
            var img = GameUi.Find(back, "background_image", 0);
            if (img != null) img.style.display = DisplayStyle.None;
            back.style.backgroundColor = Affiche.Night;
        }
    }

    // Les blocs du jeu : « layout-block-base-container » et « layout-tile-base-container », avec parfois un cadre à part
    // (« Border_TIle », « Tile_Border »). On ne redescend pas loin dans un bloc déjà habillé : le parcours reste court
    // même sur un écran de plusieurs milliers d'éléments.
    void Tiles(VisualElement e, int depth, int inside = 0)
    {
        if (depth > 60) return;
        var n = e.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = e[i];
            if (c == null) continue;
            var name = c.name;
            var block = name == "layout-block-base-container" || name == "layout-tile-base-container";
            var frame = name == "Border_TIle" || name == "Tile_Border";
            if ((block || frame) && !c.ClassListContains(Done))
            {
                c.AddToClassList(Done);
                Affiche.Round(c, 0);
                if (block)
                {
                    c.style.backgroundColor = Tile;
                    Affiche.Border(c, Affiche.Line, 1);
                    c.style.borderTopWidth = 3;
                    c.style.borderTopColor = Affiche.Amber;
                }
                if (_tiles++ == 0) Plugin.Log.LogInfo($"Skin FM Immersion : premier bloc habillé ({name}).");
            }
            var deep = block || frame ? 1 : inside > 0 ? inside + 1 : 0;
            if (deep <= 6) Tiles(c, depth + 1, deep);
        }
    }

    // ---------- relevé des écrans (diagnostic) ----------

    // Pour dessiner le skin écran par écran sans tâtonner : à chaque changement d'écran, deux secondes plus tard, le
    // plugin note dans BepInEx\config\fmimmersion-skin-releves\<écran>.json les éléments de l'écran avec leur nom, leur
    // type, leur place et leur style calculé (fond, arrondi, bordure). Lecture seule, un fichier par écran.
    string _screen = "";
    float _dumpAt = -1f;

    void Survey(VisualElement root)
    {
        var body = GameUi.Child(root, "MenuBody");
        var first = body != null && body.childCount > 0 ? body[0] : null;
        var name = first?.name ?? "";
        if (name != _screen) { _screen = name; _dumpAt = Time.unscaledTime + 2f; return; }
        if (_dumpAt < 0 || Time.unscaledTime < _dumpAt || name.Length == 0) return;
        _dumpAt = -1f;
        var dir = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "fmimmersion-skin-releves");
        var file = System.IO.Path.Combine(dir, Safe(name) + ".json");
        if (System.IO.File.Exists(file)) return;
        var sb = new System.Text.StringBuilder(200_000);
        var count = 0;
        Node(sb, root, 0, ref count);
        System.IO.Directory.CreateDirectory(dir);
        System.IO.File.WriteAllText(file, sb.ToString());
        Plugin.Log.LogInfo($"Skin FM Immersion : relevé de l'écran {name} ({count} éléments).");
    }

    static string Safe(string s)
    {
        var a = s.ToCharArray();
        for (var i = 0; i < a.Length; i++) if (!char.IsLetterOrDigit(a[i]) && a[i] != '-' && a[i] != '_') a[i] = '_';
        return new string(a);
    }

    static string F(float v) => v.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
    static string Hex(Color c) => $"{(int)(c.r * 255):X2}{(int)(c.g * 255):X2}{(int)(c.b * 255):X2}{(int)(c.a * 255):X2}";

    void Node(System.Text.StringBuilder sb, VisualElement e, int depth, ref int count)
    {
        if (count > 9000 || depth > 70) { sb.Append("{}"); return; }
        count++;
        var r = e.worldBound;
        var st = e.resolvedStyle;
        sb.Append("{\"n\":\"").Append(Safe(e.name ?? "")).Append("\",\"t\":\"").Append(Safe(e.GetIl2CppType().Name)).Append('"');
        if (r.width > 0 && r.height > 0)
        {
            sb.Append(",\"r\":[").Append(F(r.x)).Append(',').Append(F(r.y)).Append(',').Append(F(r.width)).Append(',').Append(F(r.height)).Append(']');
            var bg = st.backgroundColor;
            if (bg.a > 0.01f) sb.Append(",\"bg\":\"").Append(Hex(bg)).Append('"');
            if (st.borderTopLeftRadius > 0.1f) sb.Append(",\"rad\":").Append(F(st.borderTopLeftRadius));
            if (st.borderTopWidth > 0.1f) sb.Append(",\"bw\":").Append(F(st.borderTopWidth)).Append(",\"bc\":\"").Append(Hex(st.borderTopColor)).Append('"');
            if (e.GetIl2CppType().Name.Contains("Text") || e.GetIl2CppType().Name == "Label")
                sb.Append(",\"fs\":").Append(F(st.fontSize)).Append(",\"c\":\"").Append(Hex(st.color)).Append('"');
        }
        var n = r.width > 0 && r.height > 0 ? e.childCount : 0;
        if (n > 0)
        {
            sb.Append(",\"e\":[");
            for (var i = 0; i < n; i++)
            {
                var c = e[i];
                if (c == null) continue;
                if (i > 0) sb.Append(',');
                Node(sb, c, depth + 1, ref count);
            }
            sb.Append(']');
        }
        sb.Append('}');
    }

    void Fail(Exception e)
    {
        _errors++;
        Plugin.Log.LogWarning($"Skin (habillage) : erreur {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10) { _stopped = true; Plugin.Log.LogError("Skin (habillage) : trop d'erreurs, arrêté."); }
    }
}

/// <summary>Repères dans l'interface de FM27 : son document principal et la recherche d'un élément par son nom.</summary>
internal static class GameUi
{
    static VisualElement? _root;

    internal static VisualElement? Root()
    {
        if (_root != null && _root.panel != null) return _root;
        _root = null;
        var docs = UnityCore::UnityEngine.Object.FindObjectsOfType<UIDocument>();
        if (docs == null) return null;
        foreach (var doc in docs)
        {
            var r = doc == null ? null : doc.rootVisualElement;
            if (r != null && r.name == "MainUIDocument-container") { _root = r; break; }
        }
        return _root;
    }

    internal static VisualElement? Child(VisualElement parent, string name)
    {
        var n = parent.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = parent[i];
            if (c != null && c.name == name) return c;
        }
        return null;
    }

    /// <summary>Premier descendant de ce nom (parcours en profondeur, borné).</summary>
    internal static VisualElement? Find(VisualElement e, string name, int depth)
    {
        if (depth > 40) return null;
        var n = e.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = e[i];
            if (c == null) continue;
            if (c.name == name) return c;
            var f = Find(c, name, depth + 1);
            if (f != null) return f;
        }
        return null;
    }
}
