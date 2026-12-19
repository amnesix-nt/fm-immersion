extern alias UnityCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;
using FontAsset = UnityEngine.TextCore.Text.FontAsset;

namespace Archivix;

// Écrans FM Immersion dans FM27 (skin « Feuille de match », 0.8.0 ; « Aujourd'hui » seul depuis 0.6.5). Même principe
// que la conférence de presse (PressWindow) : un panneau UI Toolkit à nous, posé PAR-DESSUS l'interface du jeu, qui
// n'envoie rien au jeu. Habillage commun dans Feuille.cs.
//
// - FM Immersion écrit dans <Dossier>\fmimmersion-aujourdhui.json (format fmi-aujourdhui/2, /1 encore lu) le briefing
//   de l'adjoint, la gazette (une et articles), les dépêches récentes et l'avant-match, déjà rédigés dans la langue du joueur.
// - Le plugin relit ce fichier toutes les 5 s (thread à part). Le panneau ne s'ouvre jamais tout seul : F7 l'ouvre ou
//   le ferme, le bouton « Fermer » aussi. Quatre onglets : Aujourd'hui, Gazette (page par page), Dépêches, Avant-match.
public class TodayWindow : MonoBehaviour
{
    public TodayWindow(IntPtr p) : base(p) { }

    internal const string File_ = "fmimmersion-aujourdhui.json";

    static volatile TodayData? _incoming;

    TodayData? _data;
    string _tab = "today";
    int _page;
    bool _open, _stopped, _fontOk;
    int _errors;
    float _retryAt;
    GameObject? _go;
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
                _data = fresh;
                if (_layer != null) Rebuild();
            }
            var kb = Keyboard.current;
            if (kb != null && kb.f7Key.wasPressedThisFrame) Show(!_open);
            if (_open && _layer == null && Time.unscaledTime > _retryAt) { _retryAt = Time.unscaledTime + 3f; Rebuild(); }
        }
        catch (Exception e) { Fail("image", e); }
    }

    void Show(bool open)
    {
        _open = open;
        if (open && _layer == null) Rebuild();
        if (_layer == null) return;
        if (open) EnsureFont();
        _layer.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // ---------- construction ----------

    void Rebuild()
    {
        try
        {
            if (_layer == null)
            {
                var root = OwnPanel();
                if (root == null) return;
                _layer = new VisualElement { pickingMode = PickingMode.Ignore };
                _layer.style.position = Position.Absolute;
                _layer.style.left = 0; _layer.style.top = 0; _layer.style.right = 0; _layer.style.bottom = 0;
                // Collé à droite, sous la barre du haut du jeu : on voit encore l'écran de FM à gauche.
                _layer.style.alignItems = Align.FlexEnd;
                _layer.style.justifyContent = Justify.FlexStart;
                _layer.style.paddingTop = 90; _layer.style.paddingRight = 24;
                root.Add(_layer);
                _layer.BringToFront();
                EnsureFont();
            }
            _layer.Clear();
            _layer.style.display = _open ? DisplayStyle.Flex : DisplayStyle.None;

            var w = Feuille.Sheet(34, 520);
            _layer.Add(w);

            var d = _data;
            // En-tête : nom, club et date, bouton Fermer ; double filet d'encre comme une feuille de match.
            var head = Feuille.Row();
            var titles = new VisualElement();
            titles.style.flexGrow = 1;
            titles.Add(Feuille.Text((d?.Heading ?? "FM Immersion").ToUpperInvariant(), 18, Feuille.Ink, true));
            if (d != null && d.Sub.Length > 0) titles.Add(Feuille.Text(d.Sub, 13, Feuille.InkSoft));
            head.Add(titles);
            head.Add(Feuille.Ghost(d?.Ui.Close ?? "Fermer", () => Show(false), e => Fail("clic", e)));
            w.Add(head);
            w.Add(Feuille.Rule(2, 8));
            if (d == null)
            {
                w.Add(Feuille.Text("Ouvre FM Immersion sur ton PC : il prépare ici le briefing de l'adjoint, la gazette et l'avant-match.", 15, Feuille.Ink));
                return;
            }

            var tabs = Feuille.Row();
            tabs.style.marginBottom = 10;
            foreach (var (id, label) in new[] { ("today", d.Ui.Tabs.Today), ("gazette", d.Ui.Tabs.Gazette), ("breaking", d.Ui.Tabs.Breaking), ("match", d.Ui.Tabs.Match) })
                tabs.Add(Feuille.Tab(label, _tab == id, () => Go(id), e => Fail("clic", e)));
            w.Add(tabs);

            switch (_tab)
            {
                case "gazette": GazetteTab(w, d); break;
                case "breaking": BreakingTab(w, d); break;
                case "match": MatchTab(w, d); break;
                default: TodayTab(w, d); break;
            }

            if (d.Ui.Hint.Length > 0)
            {
                w.Add(Feuille.Rule(1, 10));
                w.Add(Feuille.Text(d.Ui.Hint, 11, Feuille.InkSoft));
            }
        }
        catch (Exception e) { _layer = null; Fail("construction", e); }
    }

    void Go(string tab)
    {
        _tab = tab;
        Rebuild();
    }

    // ---------- onglets ----------

    void TodayTab(VisualElement w, TodayData d)
    {
        // Le prochain match en une ligne, cliquable vers l'avant-match.
        if (d.Match != null)
        {
            var m = Feuille.Row();
            m.style.marginBottom = 8;
            var st = Feuille.Stamp(d.Match.Tag, Feuille.AmberDark);
            st.style.marginRight = 10;
            m.Add(st);
            var hl = Feuille.Text(d.Match.Headline, 15, Feuille.Ink, true);
            hl.style.flexGrow = 1; hl.style.flexShrink = 1;
            m.Add(hl);
            m.Add(Feuille.Marked(d.Match.When, 13));
            w.Add(m);
        }

        w.Add(Feuille.Section(d.Brief.Title));
        if (d.Brief.Items.Count == 0) w.Add(Feuille.Text(d.Brief.Empty, 15, Feuille.InkSoft));
        foreach (var it in d.Brief.Items)
        {
            var row = Feuille.Row();
            row.style.alignItems = Align.FlexStart;
            row.style.marginBottom = 6;
            row.Add(Feuille.Box(it.Tone));
            var t = Feuille.Text(it.Text, 15, Feuille.Ink);
            t.style.flexShrink = 1;
            row.Add(t);
            w.Add(row);
        }

        var g = d.Gazette;
        if (g != null)
        {
            w.Add(Feuille.Section(g.Label));
            var gt = Feuille.Marked(g.Title, 18);
            gt.style.marginBottom = 4;
            w.Add(gt);
            if (g.Lede.Length > 0) w.Add(Feuille.Text(g.Lede, 14, Feuille.Ink));
            var more = Feuille.Ghost(d.Ui.Tabs.Gazette + " ›", () => Go("gazette"), e => Fail("clic", e));
            more.style.alignSelf = Align.FlexStart;
            more.style.marginTop = 8;
            w.Add(more);
        }
    }

    void GazetteTab(VisualElement w, TodayData d)
    {
        var g = d.Gazette;
        if (g == null) { w.Add(Feuille.Text(d.Ui.GazetteEmpty, 15, Feuille.InkSoft)); return; }
        // Fichier /1 : seulement la une, recomposée à partir du chapô.
        var pages = g.Stories.Count > 0 ? g.Stories : new List<TodayStory> { new() { Title = g.Title, Body = g.Lede } };
        if (_page >= pages.Count) _page = pages.Count - 1;
        if (_page < 0) _page = 0;
        var p = pages[_page];

        var top = Feuille.Row();
        var lab = Feuille.Text(g.Label.ToUpperInvariant(), 12, Feuille.InkSoft, true);
        lab.style.flexGrow = 1;
        top.Add(lab);
        top.Add(Feuille.Text(d.Ui.Page.Replace("{{n}}", (_page + 1).ToString()).Replace("{{total}}", pages.Count.ToString()), 12, Feuille.InkSoft));
        w.Add(top);
        w.Add(Feuille.Rule(1, 6));

        var title = _page == 0 ? Feuille.Marked(p.Title, 22) : Feuille.Text(p.Title, 20, Feuille.Ink, true);
        title.style.marginBottom = 8;
        w.Add(title);
        if (p.Body.Length > 0) w.Add(Feuille.Text(p.Body, 15, Feuille.Ink));

        if (pages.Count > 1)
        {
            var nav = Feuille.Row();
            nav.style.marginTop = 12;
            nav.style.justifyContent = Justify.SpaceBetween;
            var prev = Feuille.Ghost(d.Ui.Prev, () => { _page = Math.Max(0, _page - 1); Rebuild(); }, e => Fail("clic", e));
            var next = Feuille.Primary(d.Ui.Next, () => { _page = Math.Min(pages.Count - 1, _page + 1); Rebuild(); }, e => Fail("clic", e));
            if (_page == 0) prev.style.display = DisplayStyle.None;
            if (_page == pages.Count - 1) next.style.display = DisplayStyle.None;
            nav.Add(prev);
            nav.Add(new VisualElement());
            nav.Add(next);
            w.Add(nav);
        }
    }

    void BreakingTab(VisualElement w, TodayData d)
    {
        if (d.Breaking.Items.Count == 0) { w.Add(Feuille.Text(d.Breaking.Empty, 15, Feuille.InkSoft)); return; }
        var first = true;
        foreach (var n in d.Breaking.Items)
        {
            if (!first) w.Add(Feuille.Rule(1, 8));
            first = false;
            var top = Feuille.Row();
            top.style.marginBottom = 4;
            var st = Feuille.Stamp(n.Tag, n.Tone == "good" ? Feuille.Green : n.Tone == "bad" ? Feuille.Red : Feuille.Ink);
            st.style.marginRight = 10;
            top.Add(st);
            top.Add(Feuille.Text(n.Date, 12, Feuille.InkSoft));
            w.Add(top);
            w.Add(Feuille.Text(n.Title, 16, Feuille.Ink, true));
            if (n.Body.Length > 0) w.Add(Feuille.Text(n.Body, 14, Feuille.Ink));
        }
    }

    void MatchTab(VisualElement w, TodayData d)
    {
        var m = d.Match;
        if (m == null) { w.Add(Feuille.Text(d.Ui.MatchEmpty, 15, Feuille.InkSoft)); return; }
        var top = Feuille.Row();
        top.style.marginBottom = 6;
        var st = Feuille.Stamp(m.Tag, Feuille.AmberDark);
        st.style.marginRight = 10;
        top.Add(st);
        top.Add(Feuille.Marked(m.When, 13));
        w.Add(top);
        w.Add(Feuille.Text(m.Headline, 22, Feuille.Ink, true));
        w.Add(Feuille.Rule(2, 8));
        var even = false;
        foreach (var r in m.Rows)
        {
            // Lignes de formulaire : étiquette à gauche, valeur à droite, une ligne sur deux teintée.
            var row = Feuille.Row();
            row.style.alignItems = Align.FlexStart;
            Feuille.Pad(row, 6, 4);
            if (even) row.style.backgroundColor = Feuille.PaperDeep;
            even = !even;
            var l = Feuille.Text(r.Label, 13, Feuille.InkSoft, true);
            l.style.width = new Length(38, LengthUnit.Percent);
            l.style.flexShrink = 0;
            row.Add(l);
            var v = Feuille.Text(r.Value, 14, Feuille.Ink);
            v.style.flexShrink = 1;
            row.Add(v);
            w.Add(row);
        }
        if (m.Threat.Length > 0)
        {
            var q = Feuille.Text("« " + m.Threat + " »", 14, Feuille.Ink);
            q.style.unityFontStyleAndWeight = FontStyle.Italic;
            q.style.marginTop = 10;
            q.style.paddingLeft = 10;
            q.style.borderLeftWidth = 3;
            q.style.borderLeftColor = Feuille.Amber;
            w.Add(q);
        }
    }

    // Notre panneau, avec les réglages du panneau FM le plus haut (thème), au-dessus de toute l'interface du jeu.
    // Même méthode que PressWindow (validée en jeu le 11/11/2026), ordre +90 : la conférence reste au-dessus.
    VisualElement? OwnPanel()
    {
        var docs = UnityCore::UnityEngine.Object.FindObjectsOfType<UIDocument>();
        if (docs == null || docs.Length == 0) return null;
        UIDocument? best = null; float order = float.MinValue;
        foreach (var doc in docs)
        {
            if (doc == null || doc.panelSettings == null || doc.rootVisualElement == null) continue;
            if (doc.panelSettings.name == "FMImmersionPresse") continue;
            if (doc.panelSettings.sortingOrder > order) { order = doc.panelSettings.sortingOrder; best = doc; }
        }
        if (best == null) return null;
        try
        {
            var settings = UnityCore::UnityEngine.Object.Instantiate(best.panelSettings);
            settings.name = "FMImmersionAujourdhui";
            settings.sortingOrder = order + 90f;
            settings.targetTexture = null;
            _go = new GameObject("FMImmersionAujourdhui");
            UnityCore::UnityEngine.Object.DontDestroyOnLoad(_go);
            _go.hideFlags = HideFlags.HideAndDontSave;
            var ui = _go.AddComponent<UIDocument>();
            ui.panelSettings = settings;
            ui.sortingOrder = 990;
            var r = ui.rootVisualElement;
            if (r != null)
            {
                r.pickingMode = PickingMode.Ignore;
                r.style.position = Position.Absolute;
                r.style.left = 0; r.style.top = 0; r.style.right = 0; r.style.bottom = 0;
                return r;
            }
        }
        catch (Exception e) { Fail("panneau", e); }
        return best.rootVisualElement;
    }

    void EnsureFont()
    {
        if (_fontOk || _layer == null) return;
        try
        {
            var all = Resources.FindObjectsOfTypeAll<FontAsset>();
            if (all != null && all.Length > 0)
            {
                FontAsset pick = all[0];
                foreach (var a in all) if (a != null && a.name != null && a.name.Contains("Regular")) { pick = a; break; }
                _layer.style.unityFontDefinition = FontDefinition.FromSDFFont(pick);
                _fontOk = true;
                return;
            }
            var f = Font.CreateDynamicFontFromOSFont("Segoe UI", 18) ?? Font.CreateDynamicFontFromOSFont("Arial", 18);
            if (f != null) { _layer.style.unityFontDefinition = FontDefinition.FromFont(f); _fontOk = true; }
        }
        catch (Exception e) { Fail("police", e); }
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

sealed class TodayRow
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
}

sealed class TodayTabs
{
    public string Today { get; init; } = "Aujourd'hui";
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
}
