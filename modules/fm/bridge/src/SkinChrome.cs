extern alias UnityCore;
using System;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// Skin FM Immersion, couche « habillage » (0.10.0, avec le réglage SkinEnJeu) : donne aux écrans de FM27 eux-mêmes
// l'allure « Jour de match ». La palette (SkinPalette) ne change que les couleurs des feuilles de style ; ici on
// retouche l'interface du jeu là où elle est construite, en mémoire, par des styles posés sur ses éléments :
// - barres du haut : le dégradé aux couleurs du club est retiré, fond noir, filet bleu sous le menu ;
// - fond des écrans : l'image du jeu est masquée, remplacée par le fond de plateau « Direct TV » (Direct.cs, 0.12.0) ;
// - tuiles (blocs de tous les écrans) : panneau de verre sombre à angles vifs, filet bleu en tête, titres blancs penchés.
// Les éléments sont retrouvés par leur nom dans l'arbre du jeu (relevé du 19/12/2026). Aucun fichier du jeu n'est
// modifié et rien n'est envoyé au jeu ; relancer FM27 sans SkinEnJeu remet tout. Création originale de FM Immersion.
public class SkinChrome : MonoBehaviour
{
    public SkinChrome(IntPtr p) : base(p) { }

    const string Done = "fmi-habille";

    bool _stopped;
    int _errors, _tiles;
    float _next;

    // Le grand balayage (tous les éléments de l'écran, plusieurs milliers) est étalé : 150 éléments par image au plus,
    // pour ne jamais faire ramer le jeu (retour du joueur le 19/12/2026 avec un balayage d'un bloc). Il part quand
    // l'écran change, deux fois encore juste après (le jeu remplit ses blocs en plusieurs temps), puis toutes les 12 s
    // pour ce qui arrive plus tard (listes, onglets).
    const int PerFrame = 150;
    string _seen = "";
    int _burst;
    float _sweepAt;
    readonly System.Collections.Generic.List<(VisualElement E, int From)> _todo = new();

    void Update()
    {
        if (_stopped) return;
        try
        {
            // F9 (thème du jeu remis) : plus aucun habillage nouveau ; ce qui est déjà posé part au prochain lancement.
            if (!SkinPalette.On) { _todo.Clear(); return; }
            if (_todo.Count > 0) Step();
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.5f;
            var root = GameUi.Root();
            if (root == null) return;
            Bars(root);
            var key = ScreenKey(root);
            if (Plugin.SkinSurvey) Survey(root, key);
            if (key != _seen) { _seen = key; _burst = 3; _sweepAt = 0f; _todo.Clear(); }
            if (_todo.Count > 0 || Time.unscaledTime < _sweepAt) return;
            _sweepAt = Time.unscaledTime + (_burst > 0 ? 1.5f : 12f);
            if (_burst > 0) _burst--;
            foreach (var zone in Zones)
            {
                var z = GameUi.Child(root, zone);
                if (z != null) _todo.Add((z, 0));
            }
        }
        catch (Exception e) { _todo.Clear(); Fail(e); }
    }

    /// <summary>Une tranche du balayage : on dépile des éléments, on habille leurs enfants, on empile ceux à visiter.</summary>
    void Step()
    {
        var budget = PerFrame;
        while (budget > 0 && _todo.Count > 0)
        {
            var (e, from) = _todo[_todo.Count - 1];
            _todo.RemoveAt(_todo.Count - 1);
            if (e == null || e.panel == null) continue;
            budget -= 1 + Sweep(e, from, budget);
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

    void Bars(VisualElement root)
    {
        var title = GameUi.Child(root, "MenuTitle");
        var nav = title == null ? null : GameUi.Find(title, "MainNav", 0);
        if (nav != null && !nav.ClassListContains(Done))
        {
            nav.AddToClassList(Done);
            var g = GameUi.Child(nav, "Gradients");
            if (g != null) g.style.display = DisplayStyle.None;
            nav.style.backgroundColor = new Color(0f, 0f, 0f, 0.86f);
            nav.style.borderBottomWidth = 2;
            nav.style.borderBottomColor = Direct.BlueHi;
            Plugin.Log.LogInfo("Skin FM Immersion : barre du menu habillée.");
        }
        var second = title == null ? null : GameUi.Find(title, "SecondaryNavigationBar", 0);
        if (second != null && !second.ClassListContains(Done))
        {
            second.AddToClassList(Done);
            var g = GameUi.Find(second, "EntityGradient", 0);
            if (g != null) g.style.display = DisplayStyle.None;
            second.style.backgroundColor = Direct.Glass;
            second.style.borderBottomWidth = 1;
            second.style.borderBottomColor = Direct.Edge;
        }
        var back = GameUi.Child(root, "Background");
        if (back != null)
        {
            if (!back.ClassListContains(Done))
            {
                back.AddToClassList(Done);
                var img = GameUi.Find(back, "background_image", 0);
                if (img != null) img.style.display = DisplayStyle.None;
            }
            // Pendant un match, le terrain est dessiné SOUS l'interface : notre bleu nuit opaque le cachait (capture du
            // joueur, 19/12/2026). L'écran de match est le seul à vivre dans « MenuBodyMatch » (relevé OverviewPrototype) :
            // tant qu'il est rempli, pas de fond.
            var live = GameUi.Child(root, "MenuBodyMatch");
            var match = live != null && live.childCount > 0;
            if (match != _match || !_backSet)
            {
                _match = match; _backSet = true;
                // Hors match : le fond de plateau (noir bleuté, halos et faisceaux) derrière tous les écrans du jeu.
                if (match)
                {
                    back.style.backgroundColor = Affiche.Clear;
                    back.style.backgroundImage = new StyleBackground(StyleKeyword.None);
                }
                else Direct.StudioOn(back);
                if (match) Plugin.Log.LogInfo("Skin FM Immersion : match en cours, fond retiré.");
            }
        }
    }

    bool _match, _backSet;

    // Les panneaux du jeu se reconnaissent à leur style calculé plus qu'à leur nom (relevés du 19/12/2026 : Portail,
    // Effectif, Tactiques) : un fond sombre, des angles arrondis de 8 et un filet clair. Règles, sur tout élément visible :
    // - angles arrondis (2 à 9) : angles vifs, sauf les pastilles et les ronds (arrondi proche de la demi-hauteur) ;
    // - grand panneau sombre arrondi : fond bleu nuit, filet discret, liseré ambre en tête ;
    // - cases de la grille des écrans d'accueil (« GridLayoutElementContent ») : même panneau, posé derrière la case,
    //   et l'image de fond arrondie du jeu retirée ;
    // - titres des blocs (« Heading ») : en ambre, lettres espacées.
    // Le budget est tenu à l'intérieur d'un même parent (avis de relecture du 19/12/2026) : une liste de plusieurs
    // milliers de lignes est reprise à l'image suivante là où on s'est arrêté, au lieu de passer d'un bloc.
    int Sweep(VisualElement e, int from, int budget)
    {
        var n = e.childCount;
        var end = Math.Min(n, from + Math.Max(8, budget));
        if (end < n) _todo.Add((e, end));
        for (var i = from; i < end; i++)
        {
            var c = e[i];
            if (c == null) continue;
            var name = c.name ?? "";
            if (name.StartsWith("FMImmersion", StringComparison.Ordinal) || name == Back) continue;
            var st = c.resolvedStyle;
            var w = st.width;
            var h = st.height;
            // Caché ou pas encore mis en page : rien à habiller dessous pour l'instant.
            if (!(w >= 1f) || !(h >= 1f)) continue;
            if (name == "GridLayoutElementContent") Grid(c);
            else if (name == "Heading") Heading(c);
            else if (name == "ScrollView_Headers") TableHead(c);
            else if (name == "CommentaryBar") Commentary(c);
            else if (name == "scorebar") ScoreBar(c);
            else Controls(c, name, st, w, h);
            var rad = st.borderTopLeftRadius;
            if (rad >= 2f && rad <= 9.5f && Math.Min(w, h) > rad * 2.6f && !c.ClassListContains(Done))
            {
                c.AddToClassList(Done);
                Affiche.Round(c, 0);
                var bg = st.backgroundColor;
                // Les panneaux sombres seulement : un terrain vert ou un bouton coloré garde sa couleur.
                if (rad >= 6f && w > 150f && h > 60f && bg.a > 0.3f && bg.r < 0.2f && bg.g < 0.2f && bg.g <= bg.b + 0.02f)
                {
                    Panel(c);
                    if (_tiles++ == 0) Plugin.Log.LogInfo($"Skin FM Immersion : premier panneau habillé ({name}, {w:0}x{h:0}).");
                }
            }
            if (c.childCount > 0) _todo.Add((c, 0));
        }
        return end - from;
    }

    static void Panel(VisualElement c)
    {
        c.style.backgroundColor = Direct.Glass;
        Affiche.Border(c, Direct.Edge, 1);
        c.style.borderTopWidth = 3;
        c.style.borderTopColor = Direct.BlueHi;
    }

    const string Back = "FMImmersionFond";
    const string NoImage = "fmi-image-retiree";
    int _cells;

    void Grid(VisualElement grid)
    {
        var n = grid.childCount;
        for (var i = 0; i < n; i++)
        {
            var cell = grid[i];
            if (cell == null || cell.ClassListContains(Done)) continue;
            var st = cell.resolvedStyle;
            if (!(st.width > 100f) || !(st.height > 60f)) continue;
            cell.AddToClassList(Done);
            var back = new VisualElement { name = Back, pickingMode = PickingMode.Ignore };
            back.style.position = Position.Absolute;
            back.style.left = 0; back.style.right = 0; back.style.top = 0; back.style.bottom = 0;
            Panel(back);
            cell.Insert(0, back);
            Unframe(cell, st.width, st.height, 0);
            if (_cells++ == 0) Plugin.Log.LogInfo($"Skin FM Immersion : première case de grille habillée ({cell.name}).");
        }
    }

    /// <summary>Dans une case : les éléments de la taille de la case qui portent le cadre arrondi du jeu le perdent.</summary>
    void Unframe(VisualElement e, float w, float h, int depth)
    {
        if (depth > 9) return;
        var n = e.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = e[i];
            if (c == null || c.name == Back) continue;
            var st = c.resolvedStyle;
            if (Math.Abs(st.width - w) > 4f || Math.Abs(st.height - h) > 4f) continue;
            var img = st.backgroundImage;
            if (img.sprite != null || img.texture != null)
            {
                c.style.backgroundImage = new StyleBackground(StyleKeyword.None);
                c.AddToClassList(NoImage);
            }
            if (st.backgroundColor.a > 0.01f) c.style.backgroundColor = Affiche.Clear;
            if (st.borderTopWidth > 0.1f) Affiche.Border(c, Affiche.Clear, 0);
            if (st.borderTopLeftRadius > 0.1f) Affiche.Round(c, 0);
            c.AddToClassList(Done);
            Unframe(c, w, h, depth + 1);
        }
    }

    // Direct TV sur tous les écrans (0.12.0), par des règles générales plutôt qu'écran par écran :
    // - la ligne d'en-têtes de chaque tableau du jeu devient un bandeau bleu ;
    // - le choix actif d'un sélecteur (« ...-active-... ») passe en rouge antenne ;
    // - les boutons discrets du jeu (voile blanc) deviennent des boutons bleus à filet.
    void TableHead(VisualElement head)
    {
        if (head.ClassListContains(Done)) return;
        head.AddToClassList(Done);
        head.style.backgroundColor = Direct.Blue;
        head.style.borderBottomWidth = 2;
        head.style.borderBottomColor = Direct.BlueHi;
    }

    // Pendant le match (relevé OverviewPrototype) : la barre de commentaire devient un synthé de direct (noir, angles
    // vifs, repère rouge à gauche, filet blanc dessous) et le score est souligné de rouge antenne.
    void Commentary(VisualElement bar)
    {
        if (bar.ClassListContains(Done)) return;
        bar.AddToClassList(Done);
        bar.style.backgroundColor = new Color(0f, 0f, 0f, 0.86f);
        Affiche.Round(bar, 0);
        Affiche.Border(bar, Affiche.Clear, 0);
        bar.style.borderLeftWidth = 8; bar.style.borderLeftColor = Direct.Red;
        bar.style.borderBottomWidth = 2; bar.style.borderBottomColor = Direct.White;
    }

    void ScoreBar(VisualElement bar)
    {
        if (bar.ClassListContains(Done)) return;
        bar.AddToClassList(Done);
        bar.style.borderBottomWidth = 3; bar.style.borderBottomColor = Direct.Red;
    }

    static void Controls(VisualElement c, string name, IResolvedStyle st, float w, float h)
    {
        if (h < 18f || h > 48f || w < 56f || c.ClassListContains(Done)) return;
        if (name.Contains("-active-", StringComparison.Ordinal))
        {
            c.AddToClassList(Done);
            c.style.backgroundColor = Direct.Red;
            Affiche.Round(c, 0);
            return;
        }
        var bg = st.backgroundColor;
        // Le voile blanc des boutons discrets du jeu (FFFFFF23) : blanc pur, très transparent.
        if (bg.a > 0.1f && bg.a < 0.17f && bg.r > 0.98f && bg.g > 0.98f && bg.b > 0.98f && st.borderTopWidth > 0.5f)
        {
            c.AddToClassList(Done);
            c.style.backgroundColor = new Color(Direct.Blue.r, Direct.Blue.g, Direct.Blue.b, 0.85f);
            Affiche.Border(c, Direct.BlueHi, 1);
            Affiche.Round(c, 0);
        }
    }

    void Heading(VisualElement head)
    {
        if (head.ClassListContains(Done) || head.childCount == 0) return;
        head.AddToClassList(Done);
        var t = head[0];
        if (t == null) return;
        t.style.color = Direct.White;
        t.style.unityFontStyleAndWeight = FontStyle.BoldAndItalic;
        t.style.letterSpacing = 1.5f;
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
            if (e.ClassListContains(NoImage)) sb.Append(",\"img\":2");
            if (e.ClassListContains(Done)) sb.Append(",\"h\":1");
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
