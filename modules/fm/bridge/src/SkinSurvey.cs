extern alias UnityCore;
using System;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// Outil d'étude du skin (réglage SkinReleves, coupé par défaut) : note une fois la structure de chaque écran de FM27,
// pour dessiner nos écrans sans tâtonner. Lecture seule : rien n'est modifié dans l'interface du jeu. L'ancien
// habillage en mémoire (couleurs repeintes, panneaux retouchés) a été retiré le 19/12/2026 avec le skin « La Marge » :
// le jeu garde son apparence, FM Immersion n'y ajoute que sa marge.
public class SkinSurvey : MonoBehaviour
{
    public SkinSurvey(IntPtr p) : base(p) { }

    bool _stopped;
    int _errors;
    float _next;

    void Update()
    {
        if (_stopped || Time.unscaledTime < _next) return;
        _next = Time.unscaledTime + 0.5f;
        try
        {
            var root = GameUi.Root();
            if (root != null) Survey(root, ScreenKey(root));
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Relevé du skin : erreur {++_errors}/5 : {e.GetType().Name} {e.Message}");
            if (_errors >= 5) _stopped = true;
        }
    }

    static readonly string[] Zones = { "MenuBody", "ReportBody", "CardBody", "Card", "MenuBodyMatch", "MenuTitle" };

    /// <summary>L'écran du moment : le premier élément visible de chaque zone du jeu (écran, rapport, fiche).</summary>
    static string ScreenKey(VisualElement root)
    {
        var key = "";
        foreach (var zone in Zones)
        {
            var z = GameUi.Child(root, zone);
            if (z == null) continue;
            var n = z.childCount;
            for (var i = 0; i < n; i++)
            {
                var c = z[i];
                if (c == null || c.worldBound.width < 1f) continue;
                key += (key.Length > 0 ? "+" : "") + c.name;
                break;
            }
        }
        return key;
    }

    // ---------- relevé des écrans (diagnostic) ----------

    // Pour dessiner le skin écran par écran sans tâtonner : à chaque changement d'écran, deux secondes plus tard, le
    // plugin note dans BepInEx\config\fmimmersion-skin-releves-2\<écran>.json les éléments de l'écran avec leur nom, leur
    // type, leur place et leur style calculé (fond, arrondi, bordure). Lecture seule, un fichier par écran.
    string _screen = "";
    float _dumpAt = -1f;

    void Survey(VisualElement root, string name)
    {
        if (name != _screen) { _screen = name; _dumpAt = Time.unscaledTime + 2f; return; }
        if (_dumpAt < 0 || Time.unscaledTime < _dumpAt || name.Length == 0) return;
        _dumpAt = -1f;
        var dir = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "fmimmersion-skin-releves-3");
        var file = System.IO.Path.Combine(dir, Safe(name) + ".json");
        if (System.IO.File.Exists(file)) return;
        var sb = new System.Text.StringBuilder(200_000);
        // Les zones qui portent les écrans, la plus haute d'abord (fiche, rapport, puis écran) : le relevé n'est plus
        // coupé avant la fiche d'un joueur.
        var count = 0;
        sb.Append("{\"n\":\"zones\",\"r\":[0,0,1,1],\"e\":[");
        var first = true;
        foreach (var zone in new[] { "Card", "CardBody", "ReportBody", "MenuBodyMatch", "MenuBody", "MenuTitle" })
        {
            var z = GameUi.Child(root, zone);
            if (z == null) continue;
            if (!first) sb.Append(',');
            first = false;
            var part = 0;
            Node(sb, z, 0, ref part);
            count += part;
        }
        sb.Append("]}");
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
            var img = st.backgroundImage;
            if (img.sprite != null || img.texture != null) sb.Append(",\"img\":1");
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
