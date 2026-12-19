extern alias UnityCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// Accueil FM Immersion dans FM27 (skin « Jour de match », 0.10.0 : plein écran ; onglets papier en 0.8.0, « Aujourd'hui »
// seul depuis 0.6.5). Même principe que la conférence de presse (PressWindow) : un panneau UI Toolkit à nous, posé
// PAR-DESSUS l'interface du jeu, qui n'envoie rien au jeu. Habillage dans Affiche.cs.
//
// - FM Immersion écrit dans <Dossier>\fmimmersion-aujourdhui.json (format fmi-aujourdhui/2, /1 encore lu) le briefing
//   de l'adjoint, la gazette (une et articles), les dépêches récentes et l'avant-match, déjà rédigés dans la langue du joueur.
// - Le plugin relit ce fichier toutes les 5 s (thread à part). Pas de touche : une entrée « FM Immersion » est ajoutée
//   au menu principal du jeu, et la page s'affiche dans la zone de contenu du jeu (voir Attach). Trois écrans : Jour de match (affiche, adjoint, cartes), Gazette, Dépêches.
public class TodayWindow : MonoBehaviour
{
    public TodayWindow(IntPtr p) : base(p) { }

    internal const string File_ = "fmimmersion-aujourdhui.json";

    static volatile TodayData? _incoming;

    TodayData? _data;
    string _tab = "today";
    int _page;
    bool _open, _stopped;
    int _errors;
    float _scanAt;
    // Nos éléments posés DANS l'interface du jeu : l'entrée du menu principal et la page, sous les barres du jeu.
    VisualElement? _nav, _body;
    Label? _navText;
    readonly Dictionary<string, Texture2D?> _faces = new();
    VisualElement? _layer;

    // ---------- lecture du fichier (thread à part, jamais sur le thread du jeu) ----------

    internal static void StartWatcher()
    {
        new Thread(() =>
        {
            string? lastText = null;
            while (true)
            {
                try
                {
                    var path = Path.Combine(Plugin.DataDir, File_);
                    var text = File.Exists(path) ? File.ReadAllText(path) : null;
                    if (text != lastText)
                    {
                        lastText = text;
                        _incoming = (text == null ? null : TodayData.Parse(text)) ?? TodayData.None;
                    }
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Aujourd'hui : lecture de {File_} impossible ({e.Message})."); }
                Thread.Sleep(5_000);
            }
        }) { IsBackground = true, Name = "FMImmersionAujourdhui" }.Start();
    }

    // ---------- boucle Unity ----------

    void Update()
    {
        if (_stopped) return;
        try
        {
            var inc = _incoming;
            if (inc != null)
            {
                _incoming = null;
                // Nouveau numéro de la gazette : on revient à la une.
                var fresh = inc == TodayData.None ? null : inc;
                if (fresh?.Gazette?.Title != _data?.Gazette?.Title) _page = 0;
                // L'avant-match est maintenant sur l'accueil : un ancien onglet y ramène.
                if (_tab == "match") _tab = "today";
                _data = fresh;
                if (_layer != null) Rebuild();
            }
            // Plus de touche : on s'installe dans le menu du jeu, et on s'y réinstalle si le jeu reconstruit son interface.
            if (Time.unscaledTime > _scanAt) { _scanAt = Time.unscaledTime + 1.5f; Attach(); }
        }
        catch (Exception e) { Fail("image", e); }
    }

    void Show(bool open)
    {
        _open = open;
        if (_navText != null)
        {
            _navText.style.color = open ? Affiche.Amber : Affiche.Text_;
            _navText.style.borderBottomColor = open ? Affiche.Amber : Affiche.Clear;
        }
        if (open) Rebuild();
        if (_layer == null) return;
        if (open && _body != null) _layer.style.top = _body.worldBound.y;
        _layer.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // ---------- installation dans l'interface du jeu ----------

    // L'interface de FM27 (relevée le 19/12/2026) : un document « MainUIDocument-container » avec la barre de titre
    // (« MenuTitle », qui porte le menu principal « ManagingClubButtons » : Portail, Effectif...) puis le contenu
    // (« MenuBody », « ReportBody »). On ajoute une entrée « FM Immersion » en tête du menu, et notre page comme une
    // couche du jeu, juste au-dessus du contenu et sous ses fenêtres (cartes, dialogues). Un clic dans la barre de titre
    // du jeu (autre menu, Continuer) referme notre page : on se comporte comme un écran du jeu. Rien n'est envoyé au jeu.
    void Attach()
    {
        if (_nav != null && _nav.panel != null && _layer != null && _layer.panel != null) return;
        var docs = UnityCore::UnityEngine.Object.FindObjectsOfType<UIDocument>();
        if (docs == null) return;
        VisualElement? root = null;
        foreach (var doc in docs)
        {
            var r = doc == null ? null : doc.rootVisualElement;
            if (r != null && r.name == "MainUIDocument-container") { root = r; break; }
        }
        if (root == null) return;
        var title = Child(root, "MenuTitle");
        var body = Child(root, "MenuBody");
        var buttons = title == null ? null : Find(title, "ManagingClubButtons", 0);
        // Pas de club (sans emploi, menu de démarrage) : pas de menu, on attend.
        if (title == null || body == null || buttons == null) return;

        _nav?.RemoveFromHierarchy();
        _layer?.RemoveFromHierarchy();
        _body = body;

        _nav = new VisualElement { name = "FMImmersionNav" };
        _nav.style.justifyContent = Justify.Center;
        _nav.style.paddingLeft = 14; _nav.style.paddingRight = 14;
        _navText = Affiche.Text("FM IMMERSION", 15, Affiche.Text_, true);
        _navText.style.borderBottomWidth = 2;
        _navText.style.borderBottomColor = Affiche.Clear;
        // Même police et même taille que les entrées du jeu.
        var sample = Find(buttons, "text", 0);
        if (sample != null)
        {
            Affiche.FontSource = sample;
            _navText.style.unityFontDefinition = sample.resolvedStyle.unityFontDefinition;
            if (sample.resolvedStyle.fontSize > 6f) _navText.style.fontSize = sample.resolvedStyle.fontSize;
        }
        _nav.Add(_navText);
        _nav.RegisterCallback<ClickEvent>((EventCallback<ClickEvent>)(_ =>
        {
            try { Show(true); } catch (Exception e) { Fail("menu", e); }
        }));
        buttons.Insert(0, _nav);

        // Un clic ailleurs dans la barre du jeu : on rend la main au jeu (notre propre entrée rouvre aussitôt la page).
        title.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ =>
        {
            try { if (_open) Show(false); } catch (Exception e) { Fail("menu", e); }
        }), TrickleDown.TrickleDown);

        _layer = new VisualElement { name = "FMImmersionPage", pickingMode = PickingMode.Position };
        _layer.style.position = Position.Absolute;
        _layer.style.left = 0; _layer.style.right = 0; _layer.style.bottom = 0;
        _layer.style.top = body.worldBound.y;
        _layer.style.backgroundColor = Affiche.Night;
        _layer.style.display = DisplayStyle.None;
        var report = Child(root, "ReportBody");
        root.Insert(root.IndexOf(report ?? body) + 1, _layer);
        Plugin.Log.LogInfo("FM Immersion : entrée ajoutée au menu du jeu.");
        if (_open) Show(true);
    }

    static VisualElement? Child(VisualElement parent, string name)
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
    static VisualElement? Find(VisualElement e, string name, int depth)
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

    // ---------- construction ----------

    void Rebuild()
    {
        try
        {
            if (_layer == null) return;
            _layer.Clear();
            var d = _data;
            // Notre barre, sous celles du jeu : les écrans de FM Immersion, le club et la date du relevé.
            var bar = Affiche.Row();
            bar.style.backgroundColor = Affiche.Bar;
            bar.style.flexShrink = 0;
            Affiche.Pad(bar, 28, 10);
            if (d != null)
                foreach (var (id, label) in new[] { ("today", d.Ui.Tabs.Home), ("gazette", d.Ui.Tabs.Gazette), ("breaking", d.Ui.Tabs.Breaking) })
                    bar.Add(Affiche.Nav(label, _tab == id, () => Go(id), e => Fail("clic", e)));
            var gap = new VisualElement();
            gap.style.flexGrow = 1;
            bar.Add(gap);
            if (d != null && d.Sub.Length > 0)
            {
                var sub = Affiche.Text(d.Sub, 13, Affiche.Soft);
                sub.style.marginRight = 18;
                bar.Add(sub);
            }
            _layer.Add(bar);

            if (d == null)
            {
                var wait = Affiche.Text("Ouvre FM Immersion sur ton PC : il prépare ici ton jour de match, la gazette et les dépêches.", 18, Affiche.Text_);
                wait.style.marginLeft = 48; wait.style.marginTop = 48;
                _layer.Add(wait);
                return;
            }

            switch (_tab)
            {
                case "gazette": GazetteTab(Column(), d); break;
                case "breaking": BreakingTab(Column(), d); break;
                default: Home(d); break;
            }
        }
        catch (Exception e) { Fail("construction", e); }
    }

    void Go(string tab)
    {
        _tab = tab;
        Rebuild();
    }

    /// <summary>Colonne de lecture centrée (gazette, dépêches).</summary>
    VisualElement Column()
    {
        var c = new VisualElement();
        c.style.alignSelf = Align.Center;
        c.style.width = new Length(52, LengthUnit.Percent);
        c.style.minWidth = 620;
        c.style.marginTop = 36;
        _layer!.Add(c);
        return c;
    }

    // ---------- accueil « Jour de match » ----------

    void Home(TodayData d)
    {
        var m = d.Match;
        var p = d.Poster;

        // L'affiche : le match en très grand à gauche, le duel des deux hommes du match à droite.
        var hero = Affiche.Row();
        hero.style.alignItems = Align.Stretch;
        hero.style.flexGrow = 1.25f; hero.style.flexShrink = 1; hero.style.flexBasis = 0;
        hero.style.paddingLeft = 48; hero.style.paddingRight = 28; hero.style.paddingTop = 30; hero.style.paddingBottom = 22;
        _layer!.Add(hero);

        var left = new VisualElement();
        left.style.flexGrow = 1.3f; left.style.flexShrink = 1; left.style.flexBasis = 0;
        left.style.justifyContent = Justify.Center;
        left.style.paddingRight = 28;
        hero.Add(left);

        if (m != null)
        {
            left.Add(Affiche.Cap(m.When.Length > 0 ? $"{m.Tag} · {m.When}" : m.Tag, Affiche.Amber));
            // Notre club en ambre, l'adversaire en blanc, dans l'ordre domicile puis extérieur.
            var sep = m.Headline.IndexOf(" – ", StringComparison.Ordinal);
            var top = p?.Top.Length > 0 ? p.Top : sep > 0 ? m.Headline[..sep] : m.Headline;
            var bottom = p?.Bottom.Length > 0 ? p.Bottom : sep > 0 ? m.Headline[(sep + 3)..] : "";
            var mineTop = p != null && p.Mine == "top";
            var size = Math.Max(top.Length, bottom.Length) > 16 ? 52 : 70;
            var t1 = Affiche.Big(top, size, mineTop ? Affiche.Amber : Affiche.Text_);
            t1.style.marginTop = 10;
            left.Add(t1);
            if (bottom.Length > 0) left.Add(Affiche.Big(bottom, size, mineTop ? Affiche.Text_ : Affiche.Amber));

            var chips = Affiche.Row();
            chips.style.marginTop = 14; chips.style.marginBottom = 16;
            var first = true;
            if (p != null && p.Chips.Count > 0)
                foreach (var c in p.Chips) { chips.Add(Affiche.Chip(c, first)); first = false; }
            else
                foreach (var r in m.Rows) { if (chips.childCount >= 3) break; chips.Add(Affiche.Chip(r.Value, first)); first = false; }
            left.Add(chips);
        }
        else
        {
            left.Add(Affiche.Cap(d.Heading, Affiche.Amber));
            var t = Affiche.Big(d.Ui.MatchEmpty, 40, Affiche.Text_);
            t.style.marginTop = 10; t.style.marginBottom = 16;
            left.Add(t);
        }

        // Le mot de l'adjoint, sous le titre : trois lignes au plus, la suite dans le jeu.
        var adj = new VisualElement();
        adj.style.backgroundColor = Affiche.Panel;
        adj.style.borderLeftWidth = 4; adj.style.borderLeftColor = Affiche.Amber;
        Affiche.Pad(adj, 18, 12);
        adj.Add(Affiche.Cap(d.Brief.Title, Affiche.Amber));
        if (d.Brief.Items.Count == 0)
        {
            var none = Affiche.Text(d.Brief.Empty, 16, Affiche.Soft);
            none.style.marginTop = 6;
            adj.Add(none);
        }
        var shown = 0;
        foreach (var it in d.Brief.Items)
        {
            if (shown++ >= 4) break;
            var row = Affiche.Row();
            row.style.alignItems = Align.FlexStart;
            row.style.marginTop = 6;
            row.Add(Affiche.Dot(it.Tone));
            var t = Affiche.Text(it.Text, 16, Affiche.Text_);
            t.style.flexShrink = 1;
            row.Add(t);
            adj.Add(row);
        }
        left.Add(adj);

        if (p != null && (p.Us != null || p.Them != null))
        {
            var duel = Affiche.Row();
            duel.style.alignItems = Align.Stretch;
            duel.style.flexGrow = 1; duel.style.flexShrink = 1; duel.style.flexBasis = 0;
            hero.Add(duel);
            if (p.Us != null) duel.Add(FaceCard(p.Us, Affiche.Amber, Affiche.PanelHi, false));
            if (p.Them != null) duel.Add(FaceCard(p.Them, Affiche.Red, Affiche.RedDeep, p.Us != null));
        }

        // Trois cartes : la gazette, les dépêches, l'avant-match.
        var cards = Affiche.Row();
        cards.style.alignItems = Align.Stretch;
        cards.style.flexGrow = 1; cards.style.flexShrink = 1; cards.style.flexBasis = 0;
        cards.style.paddingLeft = 28; cards.style.paddingRight = 28; cards.style.paddingBottom = 18;
        _layer.Add(cards);

        var g = d.Gazette;
        var gc = Affiche.Card(Affiche.Amber);
        gc.style.marginRight = 16;
        gc.Add(Affiche.Cap(g?.Label ?? d.Ui.Tabs.Gazette, Affiche.Amber));
        if (g == null) gc.Add(Spaced(Affiche.Text(d.Ui.GazetteEmpty, 15, Affiche.Soft), 8));
        else
        {
            gc.Add(Spaced(Affiche.Big(g.Title, g.Title.Length > 60 ? 22 : 28, Affiche.Text_), 10));
            if (g.Lede.Length > 0) gc.Add(Spaced(Affiche.Text(g.Lede, 14, Affiche.Soft), 8));
            gc.Add(Spaced(Affiche.Primary(d.Ui.Tabs.Gazette + " ›", () => Go("gazette"), e => Fail("clic", e)), 12));
        }
        cards.Add(gc);

        var bc = Affiche.Card(Affiche.Amber);
        bc.style.marginRight = 16;
        bc.Add(Affiche.Cap(d.Breaking.Title, Affiche.Amber));
        if (d.Breaking.Items.Count == 0) bc.Add(Spaced(Affiche.Text(d.Breaking.Empty, 15, Affiche.Soft), 8));
        var nb = 0;
        foreach (var n in d.Breaking.Items)
        {
            if (nb++ >= 3) break;
            var top = Affiche.Row();
            top.style.marginTop = 10;
            var tag = Affiche.Cap(n.Tag, Affiche.Tone(n.Tone == "info" ? "warn" : n.Tone));
            tag.style.marginRight = 10;
            top.Add(tag);
            top.Add(Affiche.Text(n.Date, 12, Affiche.Soft));
            bc.Add(top);
            bc.Add(Affiche.Text(n.Title, 16, Affiche.Text_, true));
        }
        if (d.Breaking.Items.Count > 0) bc.Add(Spaced(Affiche.Ghost(d.Breaking.Title + " ›", () => Go("breaking"), e => Fail("clic", e)), 12));
        cards.Add(bc);

        var mc = Affiche.Card(Affiche.Amber);
        mc.Add(Affiche.Cap(d.Ui.Tabs.Match, Affiche.Amber));
        if (m == null) mc.Add(Spaced(Affiche.Text(d.Ui.MatchEmpty, 15, Affiche.Soft), 8));
        else
        {
            foreach (var r in m.Rows)
            {
                var row = Affiche.Row();
                row.style.alignItems = Align.FlexStart;
                row.style.marginTop = 7; row.style.paddingBottom = 6;
                row.style.borderBottomWidth = 1; row.style.borderBottomColor = Affiche.Line;
                var l = Affiche.Text(r.Label, 13, Affiche.Soft);
                l.style.width = new Length(38, LengthUnit.Percent);
                l.style.flexShrink = 0;
                row.Add(l);
                var v = Affiche.Text(r.Value, 14, Affiche.Text_, true);
                v.style.flexShrink = 1;
                row.Add(v);
                mc.Add(row);
            }
            if (m.Threat.Length > 0)
            {
                var q = Affiche.Text("« " + m.Threat + " »", 14, Affiche.Text_);
                q.style.unityFontStyleAndWeight = FontStyle.Italic;
                q.style.marginTop = 10; q.style.paddingLeft = 10;
                q.style.borderLeftWidth = 3; q.style.borderLeftColor = Affiche.Amber;
                mc.Add(q);
            }
        }
        cards.Add(mc);

        // Le fil, en bas : les titres des dépêches sur une ligne.
        var tick = Affiche.Row();
        tick.style.backgroundColor = Affiche.Bar;
        tick.style.flexShrink = 0;
        tick.style.height = 36;
        tick.style.overflow = Overflow.Hidden;
        var lf = Affiche.Text(d.Ui.Wire.ToUpperInvariant(), 14, Affiche.Night, true);
        lf.style.backgroundColor = Affiche.Amber;
        lf.style.height = new Length(100, LengthUnit.Percent);
        lf.style.unityTextAlign = TextAnchor.MiddleCenter;
        lf.style.flexShrink = 0;
        Affiche.Pad(lf, 16, 0);
        tick.Add(lf);
        foreach (var n in d.Breaking.Items)
        {
            var tg = Affiche.Text(n.Tag.ToUpperInvariant(), 13, Affiche.Amber, true);
            tg.style.marginLeft = 22; tg.style.marginRight = 6; tg.style.flexShrink = 0;
            tg.style.whiteSpace = WhiteSpace.NoWrap;
            tick.Add(tg);
            var tt = Affiche.Text(n.Title, 13, Affiche.Text_);
            tt.style.flexShrink = 0;
            tt.style.whiteSpace = WhiteSpace.NoWrap;
            tick.Add(tt);
        }
        _layer.Add(tick);
    }

    static T Spaced<T>(T e, float top) where T : VisualElement
    {
        e.style.marginTop = top;
        return e;
    }

    /// <summary>Un homme du match : son visage en grand (ou son initiale), puis son nom et sa ligne.</summary>
    VisualElement FaceCard(TodayFace f, Color accent, Color bg, bool spaced)
    {
        var c = new VisualElement();
        c.style.flexGrow = 1; c.style.flexShrink = 1; c.style.flexBasis = 0;
        c.style.backgroundColor = bg;
        c.style.overflow = Overflow.Hidden;
        c.style.borderTopWidth = 4; c.style.borderTopColor = accent;
        if (spaced) c.style.marginLeft = 16;

        var photo = new VisualElement();
        photo.style.flexGrow = 1; photo.style.flexShrink = 1; photo.style.flexBasis = 0;
        photo.style.justifyContent = Justify.Center;
        var tex = Face(f.Face);
        if (tex != null)
        {
            photo.style.backgroundImage = new StyleBackground(tex);
            photo.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            photo.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Top);
        }
        else
        {
            // Pas de photo (adversaire, ou pas de pack de visages) : l'initiale en très grand, en filigrane.
            var init = Affiche.Text(f.Name.Length > 0 ? f.Name[..1].ToUpperInvariant() : "?", 150, accent, true);
            init.style.unityTextAlign = TextAnchor.MiddleCenter;
            init.style.opacity = 0.35f;
            photo.Add(init);
        }
        c.Add(photo);

        var foot = new VisualElement();
        foot.style.backgroundColor = Affiche.Bar;
        foot.style.flexShrink = 0;
        Affiche.Pad(foot, 16, 10);
        foot.Add(Affiche.Cap(f.Label, accent));
        foot.Add(Spaced(Affiche.Big(f.Name, f.Name.Length > 18 ? 22 : 28, Affiche.Text_), 6));
        if (f.Line.Length > 0) foot.Add(Affiche.Text(f.Line, 13, Affiche.Soft));
        c.Add(foot);
        return c;
    }

    /// <summary>Image d'un visage, lue une fois par fichier (PNG ou JPG du PC du joueur, 4 Mo au plus).</summary>
    Texture2D? Face(string path)
    {
        if (path.Length == 0) return null;
        if (_faces.TryGetValue(path, out var known)) return known;
        Texture2D? tex = null;
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (Path.IsPathRooted(path) && (ext == ".png" || ext == ".jpg") && File.Exists(path) && new FileInfo(path).Length <= 4 * 1024 * 1024)
            {
                tex = new Texture2D(2, 2);
                if (ImageConversion.LoadImage(tex, File.ReadAllBytes(path))) tex.hideFlags = HideFlags.HideAndDontSave;
                else tex = null;
            }
        }
        catch (Exception e) { tex = null; Fail("visage", e); }
        _faces[path] = tex;
        return tex;
    }

    // ---------- gazette et dépêches ----------

    void GazetteTab(VisualElement w, TodayData d)
    {
        var g = d.Gazette;
        if (g == null) { w.Add(Affiche.Text(d.Ui.GazetteEmpty, 16, Affiche.Soft)); return; }
        // Fichier /1 : seulement la une, recomposée à partir du chapô.
        var pages = g.Stories.Count > 0 ? g.Stories : new List<TodayStory> { new() { Title = g.Title, Body = g.Lede } };
        if (_page >= pages.Count) _page = pages.Count - 1;
        if (_page < 0) _page = 0;
        var p = pages[_page];

        var top = Affiche.Row();
        var lab = Affiche.Cap(g.Label, Affiche.Amber);
        lab.style.flexGrow = 1;
        top.Add(lab);
        top.Add(Affiche.Text(d.Ui.Page.Replace("{{n}}", (_page + 1).ToString()).Replace("{{total}}", pages.Count.ToString()), 13, Affiche.Soft));
        w.Add(top);
        w.Add(Affiche.Rule(10));

        w.Add(Spaced(Affiche.Big(p.Title, _page == 0 ? 44 : 34, _page == 0 ? Affiche.Amber : Affiche.Text_), 8));
        if (p.Body.Length > 0) w.Add(Spaced(Affiche.Text(p.Body, 18, Affiche.Text_), 14));

        if (pages.Count > 1)
        {
            var nav = Affiche.Row();
            nav.style.marginTop = 22;
            var prev = Affiche.Ghost(d.Ui.Prev, () => { _page = Math.Max(0, _page - 1); Rebuild(); }, e => Fail("clic", e));
            var next = Affiche.Primary(d.Ui.Next, () => { _page = Math.Min(pages.Count - 1, _page + 1); Rebuild(); }, e => Fail("clic", e));
            if (_page == 0) prev.style.display = DisplayStyle.None;
            if (_page == pages.Count - 1) next.style.display = DisplayStyle.None;
            nav.Add(prev);
            nav.Add(next);
            w.Add(nav);
        }
    }

    void BreakingTab(VisualElement w, TodayData d)
    {
        w.Add(Affiche.Cap(d.Breaking.Title, Affiche.Amber));
        w.Add(Affiche.Rule(10));
        if (d.Breaking.Items.Count == 0) { w.Add(Affiche.Text(d.Breaking.Empty, 16, Affiche.Soft)); return; }
        var first = true;
        foreach (var n in d.Breaking.Items)
        {
            if (!first) w.Add(Affiche.Rule(12));
            first = false;
            var top = Affiche.Row();
            var tag = Affiche.Cap(n.Tag, Affiche.Tone(n.Tone == "info" ? "warn" : n.Tone));
            tag.style.marginRight = 12;
            top.Add(tag);
            top.Add(Affiche.Text(n.Date, 13, Affiche.Soft));
            w.Add(top);
            w.Add(Spaced(Affiche.Text(n.Title, 20, Affiche.Text_, true), 4));
            if (n.Body.Length > 0) w.Add(Spaced(Affiche.Text(n.Body, 15, Affiche.Soft), 4));
        }
    }

    void Fail(string where, Exception e)
    {
        _errors++;
        Plugin.Log.LogWarning($"Aujourd'hui : erreur ({where}) {_errors}/20 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 20) { _stopped = true; Plugin.Log.LogError("Aujourd'hui : trop d'erreurs, panneau arrêté."); }
    }
}

// Contenu écrit par FM Immersion (fmi-aujourdhui/2 ; /1, sans onglets, reste lu). Tous les textes sont déjà dans la
// langue du joueur.
sealed class TodayData
{
    internal static readonly TodayData None = new() { Key = "" };
    public string Format { get; init; } = "";
    public string Key { get; init; } = "";
    public string Heading { get; init; } = "Aujourd'hui";
    public string Sub { get; init; } = "";
    public TodayBrief Brief { get; init; } = new();
    public TodayGazette? Gazette { get; init; }
    public TodayBreaking Breaking { get; init; } = new();
    public TodayMatch? Match { get; init; }
    public TodayPoster? Poster { get; init; }
    public TodayUi Ui { get; init; } = new();

    const int MaxItems = 8, MaxOthers = 3, MaxStories = 6, MaxBreaking = 5, MaxRows = 8;
    static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    internal static TodayData? Parse(string text)
    {
        var d = JsonSerializer.Deserialize<TodayData>(text, Opts);
        if (d == null || (d.Format != "fmi-aujourdhui/1" && d.Format != "fmi-aujourdhui/2") || string.IsNullOrEmpty(d.Key)) return null;
        // Bornes : le panneau n'a pas d'ascenseur, il doit tenir à l'écran.
        Cap(d.Brief.Items, MaxItems);
        if (d.Gazette != null) { Cap(d.Gazette.Others, MaxOthers); Cap(d.Gazette.Stories, MaxStories); }
        Cap(d.Breaking.Items, MaxBreaking);
        if (d.Match != null) Cap(d.Match.Rows, MaxRows);
        if (d.Poster != null) Cap(d.Poster.Chips, 4);
        return d;
    }

    static void Cap<T>(List<T> l, int max)
    {
        if (l.Count > max) l.RemoveRange(max, l.Count - max);
    }
}

sealed class TodayBrief
{
    public string Title { get; init; } = "Le mot de l'adjoint";
    public string Empty { get; init; } = "Rien d'urgent aujourd'hui.";
    public List<TodayItem> Items { get; init; } = new();
}

sealed class TodayItem
{
    public string Tone { get; init; } = "info";
    public string Text { get; init; } = "";
}

sealed class TodayGazette
{
    public string Label { get; init; } = "La Gazette";
    public string Title { get; init; } = "";
    public string Lede { get; init; } = "";
    public string Also { get; init; } = "Aussi dans ce numéro";
    public List<string> Others { get; init; } = new();
    public List<TodayStory> Stories { get; init; } = new();
}

sealed class TodayStory
{
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
}

sealed class TodayBreaking
{
    public string Title { get; init; } = "Dépêches";
    public string Empty { get; init; } = "Aucune dépêche récente.";
    public List<TodayNews> Items { get; init; } = new();
}

sealed class TodayNews
{
    public string Tag { get; init; } = "";
    public string Title { get; init; } = "";
    public string Body { get; init; } = "";
    public string Date { get; init; } = "";
    public string Tone { get; init; } = "info";
}

sealed class TodayMatch
{
    public string Tag { get; init; } = "Prochain match";
    public string Headline { get; init; } = "";
    public string When { get; init; } = "";
    public List<TodayRow> Rows { get; init; } = new();
    public string Threat { get; init; } = "";
}

// L'affiche de l'accueil (0.10.0, facultative) : les deux clubs, les étiquettes, et les deux hommes du match.
sealed class TodayPoster
{
    public string Top { get; init; } = "";
    public string Bottom { get; init; } = "";
    /// <summary>« top » ou « bottom » : la ligne de notre club, écrite en ambre.</summary>
    public string Mine { get; init; } = "bottom";
    public List<string> Chips { get; init; } = new();
    public TodayFace? Us { get; init; }
    public TodayFace? Them { get; init; }
}

sealed class TodayFace
{
    public string Label { get; init; } = "";
    public string Name { get; init; } = "";
    public string Line { get; init; } = "";
    /// <summary>Chemin d'une image du PC du joueur (pack de visages), ou vide.</summary>
    public string Face { get; init; } = "";
}

sealed class TodayRow
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
}

sealed class TodayTabs
{
    public string Today { get; init; } = "Aujourd'hui";
    public string Home { get; init; } = "Jour de match";
    public string Gazette { get; init; } = "Gazette";
    public string Breaking { get; init; } = "Dépêches";
    public string Match { get; init; } = "Avant-match";
}

sealed class TodayUi
{
    public string Close { get; init; } = "Fermer";
    public string Hint { get; init; } = "F7 pour ouvrir ou fermer ce panneau.";
    public TodayTabs Tabs { get; init; } = new();
    public string Prev { get; init; } = "‹ Précédent";
    public string Next { get; init; } = "Suivant ›";
    public string Page { get; init; } = "{{n}} / {{total}}";
    public string GazetteEmpty { get; init; } = "Pas encore de gazette pour cette partie.";
    public string MatchEmpty { get; init; } = "Pas de match prévu pour l'instant.";
    public string Wire { get; init; } = "Le fil";
}
