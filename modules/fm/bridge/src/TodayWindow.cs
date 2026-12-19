extern alias UnityCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// Accueil FM Immersion dans FM27 (skin « Jour de match »). 0.10.0 : il prend la place de la grande case du Portail du
// jeu (avant : plein écran sur F7, puis entrée de menu ; onglets papier en 0.8.0, « Aujourd'hui » seul depuis 0.6.5).
// Des éléments UI Toolkit à nous, posés dans l'interface du jeu, qui n'envoient rien au jeu. Habillage dans Affiche.cs.
//
// - FM Immersion écrit dans <Dossier>\fmimmersion-aujourdhui.json (format fmi-aujourdhui/2, /1 encore lu) le briefing
//   de l'adjoint, la gazette (une et articles), les dépêches récentes et l'avant-match, déjà rédigés dans la langue du joueur.
// - Le plugin relit ce fichier toutes les 5 s (thread à part). Ni touche ni fenêtre : voir Attach. Trois écrans :
//   Jour de match (affiche, adjoint, cartes), Gazette, Dépêches, et un bouton « Vue du jeu » pour retrouver le Portail d'origine.
public class TodayWindow : MonoBehaviour
{
    public TodayWindow(IntPtr p) : base(p) { }

    internal const string File_ = "fmimmersion-aujourdhui.json";

    static volatile TodayData? _incoming;

    /// <summary>Le contenu en cours, pour « Le Temps » (Temps.cs).</summary>
    internal static TodayData? Current;

    TodayData? _data;
    string _tab = "today";
    int _page;
    bool _stopped;
    int _errors;
    float _scanAt;
    // Notre page, posée DANS le Portail du jeu (voir Attach).
    int _facesRev;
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
        var t0 = Meter.Start();
        try
        {
            // F9 : tout ce que nous posons dans les écrans du jeu est retiré, le jeu reste d'origine.
            if (!Skin.On) { Detach(); DetachMarge(); return; }
            // Des visages demandés sont arrivés : on redessine une fois.
            if (_facesRev != Faces.Revision)
            {
                _facesRev = Faces.Revision;
                _mData = null;
                if (_layer != null && !_game) Rebuild();
            }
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
                Current = fresh;
                if (_layer != null && !_game) Rebuild();
            }
            // Ni touche ni fenêtre : on s'installe dans le Portail du jeu, et on s'y réinstalle à chaque retour dessus.
            // L'accueil en scène (Accueil.cs) tient le Portail quand le skin est actif : nous n'y posons alors plus rien.
            if (Skin.On || TempsWindow.Owns(_data)) { Detach(); DetachMarge(); return; }
            if (Time.unscaledTime > _scanAt) { _scanAt = Time.unscaledTime + 0.5f; Attach(); AttachMarge(); }
        }
        catch (Exception e) { Restore(); Fail("image", e); }
        finally { Meter.Stop(t0); }
    }

    /// <summary>Retire tout ce que nous avons posé et remontre ce que nous avions caché : le jeu d'origine.</summary>
    void Restore()
    {
        try { Detach(); } catch { }
        try { DetachMarge(); } catch { }
    }

    // ---------- installation dans l'interface du jeu ----------

    // Le Portail de FM27 (relevé du 19/12/2026) est une grille « GridLayoutElementContent » : les messages à gauche, des
    // tuiles à droite et, au centre, la grande case « PortalAdaptiveContent » (actualités, calendrier, classement).
    // Notre « Jour de match » prend la place de cette case : c'est le Portail du jeu qui devient l'accueil de FM
    // Immersion, sans touche ni fenêtre à part. Le contenu du jeu reste dessous, intact : le bouton « Vue du jeu » le
    // remontre, et « Jour de match » revient. Tant que FM Immersion n'a rien écrit, le Portail du jeu reste tel quel.
    // Rien n'est envoyé au jeu.
    VisualElement? _cell, _back;
    bool _game;

    void Attach()
    {
        if (_data == null) { Detach(); return; }
        if (_layer != null && _layer.panel != null && _cell != null && _cell.panel != null) return;
        var root = GameUi.Root();
        var body = root == null ? null : GameUi.Child(root, "MenuBody");
        var screen = body != null && body.childCount > 0 ? body[0] : null;
        if (screen == null || screen.name != "PortalScreen") return;
        var grid = GameUi.Find(screen, "GridLayoutElementContent", 0);
        var cell = grid == null ? null : GameUi.Child(grid, "PortalAdaptiveContent");
        if (cell == null || cell.childCount == 0) return;

        Detach();
        _cell = cell;
        // Même police que le menu du jeu pour nos titres.
        var title = GameUi.Child(root!, "MenuTitle");
        var buttons = title == null ? null : GameUi.Find(title, "ManagingClubButtons", 0);
        var sample = buttons == null ? null : GameUi.Find(buttons, "text", 0);
        if (sample != null) Affiche.FontSource = sample;

        _layer = new VisualElement { name = "FMImmersionPortail", pickingMode = PickingMode.Position };
        _layer.style.position = Position.Absolute;
        _layer.style.left = 0; _layer.style.right = 0; _layer.style.top = 0; _layer.style.bottom = 0;
        Direct.StudioOn(_layer);
        _layer.style.overflow = Overflow.Hidden;
        _layer.style.borderTopWidth = 3; _layer.style.borderTopColor = Direct.BlueHi;
        cell.Add(_layer);

        // Le retour vers notre accueil quand le joueur regarde la vue du jeu : un petit bouton en haut à droite de la case.
        _back = Affiche.Primary((_data?.Ui.Tabs.Home ?? "Jour de match").ToUpperInvariant() + " ›", () => View(false), e => Fail("clic", e));
        _back.name = "FMImmersionRetour";
        _back.style.position = Position.Absolute;
        _back.style.right = 10; _back.style.top = 8;
        cell.Add(_back);

        Plugin.Log.LogInfo("FM Immersion : « Jour de match » installé dans le Portail du jeu.");
        View(_game);
    }

    // Les éléments du jeu que NOUS avons cachés dans la case : eux seuls sont remontrés (le jeu en garde d'autres cachés).
    readonly List<VisualElement> _hidden = new();

    void ShowGame()
    {
        foreach (var c in _hidden)
            if (c != null && c.panel != null) c.style.display = new StyleEnum<DisplayStyle>(StyleKeyword.Null);
        _hidden.Clear();
    }

    void Detach()
    {
        ShowGame();
        _layer?.RemoveFromHierarchy();
        _back?.RemoveFromHierarchy();
        _layer = null; _back = null; _cell = null;
    }

    /// <summary>Vue du jeu (son contenu d'origine) ou notre « Jour de match » dans la case du Portail.</summary>
    void View(bool game)
    {
        _game = game;
        if (_cell == null || _layer == null || _back == null) return;
        ShowGame();
        // Notre page est construite AVANT de cacher quoi que ce soit du jeu : si elle échoue, la vue du jeu reste.
        if (!game && !Rebuild()) game = _game = true;
        if (!game)
        {
            var n = _cell.childCount;
            for (var i = 0; i < n; i++)
            {
                var c = _cell[i];
                if (c == null || (c.name ?? "").StartsWith("FMImmersion", StringComparison.Ordinal)) continue;
                // Déjà caché par le jeu : on n'y touche pas, et on ne le remontrera pas.
                if (c.resolvedStyle.display == DisplayStyle.None) continue;
                c.style.display = DisplayStyle.None;
                _hidden.Add(c);
            }
        }
        _layer.style.display = game ? DisplayStyle.None : DisplayStyle.Flex;
        _back.style.display = game ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // ---------- « La Marge » ----------

    // Le skin validé le 19/12/2026 (proposition commune avec Codex) : l'écran du jeu reste entier et dense, et l'adjoint
    // annote à côté, dans une marge à droite. Sur l'Effectif, la marge prend la place de la colonne de droite du jeu
    // (tactique, entraînement, dynamique), et chaque note porte un numéro de couleur reporté devant la ligne du joueur
    // dans le tableau du jeu. Rien n'est retiré du jeu : la marge est posée par-dessus, F9 la retire.
    const float MargeW = 342f;
    static readonly Color MargeBg = new(0.047f, 0.071f, 0.086f, 1f);   // #0C1216
    static readonly Color MargeBlue = new(0.357f, 0.616f, 1f, 1f);     // #5B9DFF
    static readonly Color MargeText = new(0.79f, 0.82f, 0.85f, 1f);    // #C9D1D8

    sealed class Note
    {
        public int Num;
        public Color Col;
        public string Head = "", Body = "", Face = "", Match = "";
    }

    VisualElement? _marge, _marks, _mView;
    TodayData? _mData;
    List<Note> _notes = new();
    string _marksSig = "";

    static Color ToneCol(string tone) => tone switch { "bad" => Direct.Red, "good" => Affiche.Green, "warn" => Affiche.Amber, _ => MargeBlue };

    static (string, string) Split(string text)
    {
        var i = text.IndexOf(" : ", StringComparison.Ordinal);
        return i > 0 && i < 48 ? (text[..i], text[(i + 3)..]) : ("", text);
    }

    /// <summary>Notes de l'Effectif : les décisions de l'adjoint, puis les joueurs du onze qui demandent un regard.</summary>
    static List<Note> SquadNotes(TodayData d)
    {
        var l = new List<Note>();
        foreach (var it in d.Brief.Items)
        {
            if (l.Count >= 3) break;
            var (h, b) = Split(it.Text);
            l.Add(new Note { Col = ToneCol(it.Tone), Head = h, Body = b, Match = it.Text });
        }
        if (d.Squad != null)
            foreach (var (tone, max) in new[] { ("bad", 3), ("warn", 3), ("good", 3) })
            {
                var n = 0;
                foreach (var p in d.Squad.Players)
                {
                    if (l.Count >= 8 || n >= max) break;
                    if (p.Tone != tone || p.Line.Length == 0) continue;
                    n++;
                    l.Add(new Note { Col = ToneCol(tone), Head = p.Name, Body = (p.Pos.Length > 0 ? p.Pos + " · " : "") + p.Line, Face = p.Face, Match = p.Name });
                }
            }
        for (var i = 0; i < l.Count; i++) l[i].Num = i + 1;
        return l;
    }

    /// <summary>Le cadre d'une marge : filet ambre à gauche, titre, sous-titre ; rend le corps à remplir.</summary>
    VisualElement MargeBox(TodayData d, string sub, out VisualElement body)
    {
        var m = new VisualElement { name = "FMImmersionMarge", pickingMode = PickingMode.Position };
        m.style.backgroundColor = MargeBg;
        m.style.borderLeftWidth = 3; m.style.borderLeftColor = Affiche.Amber;
        m.style.paddingLeft = 12; m.style.paddingRight = 12; m.style.paddingTop = 9; m.style.paddingBottom = 8;
        m.style.overflow = Overflow.Hidden;
        var t = Direct.T(d.Ui.Margin, 14, Affiche.Amber);
        t.style.letterSpacing = 1.5f;
        m.Add(t);
        if (sub.Length > 0) m.Add(Affiche.Text(sub, 11, Affiche.Soft));
        body = new VisualElement();
        body.style.flexGrow = 1; body.style.flexShrink = 1; body.style.flexBasis = 0;
        body.style.marginTop = 6;
        body.style.overflow = Overflow.Hidden;
        m.Add(body);
        return m;
    }

    static VisualElement Bubble(Note n, float size)
    {
        var b = new Label(n.Num > 0 ? n.Num.ToString() : "");
        b.pickingMode = PickingMode.Ignore;
        b.style.width = size; b.style.height = size; b.style.flexShrink = 0;
        Affiche.Round(b, size / 2f);
        b.style.backgroundColor = n.Col;
        b.style.color = Direct.Ink;
        b.style.fontSize = (int)Math.Round(size * 0.62f);
        b.style.unityFontStyleAndWeight = FontStyle.Bold;
        b.style.unityTextAlign = TextAnchor.MiddleCenter;
        b.style.marginLeft = 0; b.style.marginRight = 0; b.style.marginTop = 0; b.style.marginBottom = 0;
        b.style.paddingLeft = 0; b.style.paddingRight = 0; b.style.paddingTop = 0; b.style.paddingBottom = 0;
        return b;
    }

    VisualElement NoteRow(Note n)
    {
        var row = Affiche.Row();
        row.style.alignItems = Align.FlexStart;
        row.style.paddingTop = 6; row.style.paddingBottom = 6;
        row.style.borderTopWidth = 1; row.style.borderTopColor = Direct.Edge;
        var b = Bubble(n, n.Num > 0 ? 18f : 9f);
        b.style.marginRight = 8; b.style.marginTop = n.Num > 0 ? 1 : 5;
        row.Add(b);
        var tex = Faces.Get(n.Face);
        if (tex != null)
        {
            var f = new VisualElement();
            f.style.width = 30; f.style.height = 37; f.style.flexShrink = 0; f.style.marginRight = 8;
            f.style.backgroundImage = new StyleBackground(tex);
            f.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            f.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Top);
            row.Add(f);
        }
        var tx = new VisualElement();
        tx.style.flexGrow = 1; tx.style.flexShrink = 1; tx.style.flexBasis = 0;
        if (n.Head.Length > 0)
        {
            var h = Direct.T(n.Head, 14, Direct.White);
            h.style.whiteSpace = WhiteSpace.Normal;
            tx.Add(h);
        }
        if (n.Body.Length > 0) tx.Add(Affiche.Text(n.Body, 12, MargeText));
        row.Add(tx);
        return row;
    }

    static Label Section(string t)
    {
        var s = Direct.T(t, 12, Affiche.Amber);
        s.style.letterSpacing = 1.2f;
        s.style.marginTop = 4; s.style.paddingTop = 7;
        s.style.borderTopWidth = 2; s.style.borderTopColor = Affiche.Amber;
        return s;
    }

    /// <summary>Le bas d'une marge : le match du jour et la une de la gazette, une ligne chacun.</summary>
    static void MargeFoot(VisualElement m, TodayData d)
    {
        var foot = new VisualElement();
        foot.style.flexShrink = 0;
        foot.style.borderTopWidth = 1; foot.style.borderTopColor = Direct.Edge;
        foot.style.paddingTop = 6;
        if (d.Match != null)
        {
            var line = d.Match.Headline + (d.Match.When.Length > 0 ? " · " + d.Match.When : "");
            if (d.Poster != null) foreach (var c in d.Poster.Chips) line += " · " + c;
            foot.Add(Affiche.Text(line, 11, MargeText));
        }
        if (d.Gazette != null) foot.Add(Affiche.Text(d.Gazette.Label + " · " + d.Gazette.Title, 11, Affiche.Soft));
        m.Add(foot);
    }

    void AttachMarge()
    {
        var d = _data;
        var root = GameUi.Root();
        var body = root == null ? null : GameUi.Child(root, "MenuBody");
        var report = root == null ? null : GameUi.Child(root, "ReportBody");
        var screen = body != null && body.childCount > 0 ? body[0] : null;
        var on = d != null && Plugin.SkinInGame && screen != null && screen.name == "SquadScreen"
            && !(report != null && report.childCount > 0);
        if (!on) { DetachMarge(); return; }
        var grid = GameUi.Find(screen!, "GridLayoutElementContent", 0);
        var tac = grid == null ? null : GameUi.Child(grid, "Tactics");
        var first = grid == null ? null : GameUi.Child(grid, "FirstTeamOverview");
        if (grid == null || first == null) { DetachMarge(); return; }

        if (_marge == null || _marge.panel == null || !ReferenceEquals(_mData, d))
        {
            DetachMarge();
            _mData = d;
            _notes = SquadNotes(d!);
            var title = GameUi.Child(root!, "MenuTitle");
            var buttons = title == null ? null : GameUi.Find(title, "ManagingClubButtons", 0);
            var sample = buttons == null ? null : GameUi.Find(buttons, "text", 0);
            if (sample != null) Affiche.FontSource = sample;

            var m = MargeBox(d!, d!.Sub, out var mb);
            m.style.position = Position.Absolute;
            m.style.right = 0; m.style.bottom = 0;
            foreach (var n in _notes) mb.Add(NoteRow(n));
            var sq = d.Squad;
            if (sq != null && sq.Players.Count > 0)
            {
                mb.Add(Section(sq.Title));
                foreach (var p in sq.Players)
                {
                    var r = Affiche.Row();
                    r.style.height = 19;
                    r.style.borderBottomWidth = 1; r.style.borderBottomColor = Direct.Edge;
                    var pos = Direct.T(p.Pos, 11, Affiche.Amber);
                    pos.style.width = 46; pos.style.flexShrink = 0;
                    r.Add(pos);
                    var nm = Affiche.Text(Direct.Short(p.Name), 12, Direct.White);
                    nm.style.whiteSpace = WhiteSpace.NoWrap;
                    nm.style.flexGrow = 1; nm.style.flexShrink = 1; nm.style.flexBasis = 0;
                    nm.style.overflow = Overflow.Hidden;
                    r.Add(nm);
                    var ln = Affiche.Text(p.Line, 11, p.Tone == "info" ? Affiche.Soft : Affiche.Tone(p.Tone));
                    ln.style.whiteSpace = WhiteSpace.NoWrap;
                    ln.style.flexShrink = 0;
                    r.Add(ln);
                    mb.Add(r);
                }
            }
            MargeFoot(m, d);
            var at = report != null ? root!.IndexOf(report) + 1 : root!.childCount;
            root.Insert(Math.Min(at, root.childCount), m);
            _marge = m;

            _marks = new VisualElement { name = "FMImmersionReperes", pickingMode = PickingMode.Ignore };
            _marks.style.position = Position.Absolute;
            _marks.style.left = 0; _marks.style.right = 0; _marks.style.top = 0; _marks.style.bottom = 0;
            root.Insert(Math.Min(at + 1, root.childCount), _marks);
            _marksSig = "";
            Plugin.Log.LogInfo($"FM Immersion : marge de l'adjoint posée sur l'Effectif ({_notes.Count} notes).");
        }
        // La marge suit la colonne de droite du jeu (sa place change avec la taille de la fenêtre).
        var bw = body!.worldBound;
        _marge.style.top = bw.y;
        _marge.style.left = tac != null && tac.worldBound.width > 50 ? tac.worldBound.x - 10f : bw.x + bw.width - MargeW;
        Marks(first);
    }

    /// <summary>Reporte le numéro de chaque note devant la ligne de son joueur, dans le tableau du jeu (lignes visibles).</summary>
    void Marks(VisualElement first)
    {
        if (_marks == null) return;
        if (_mView == null || _mView.panel == null)
        {
            var table = GameUi.Find(first, "playertable", 0);
            _mView = table == null ? null : GameUi.Find(table, "View", 0);
        }
        var found = new List<(Note N, float X, float Y, float W, float H)>();
        var sig = "";
        var view = _mView;
        var clip = view?.parent;
        if (view != null && clip != null && _notes.Count > 0)
        {
            var cb = clip.worldBound;
            var rows = Math.Min(view.childCount, 80);
            for (var i = 0; i < rows; i++)
            {
                var row = view[i];
                if (row == null) continue;
                var rb = row.worldBound;
                if (rb.height < 8 || rb.y < cb.y - 2 || rb.y + rb.height > cb.y + cb.height + 2) continue;
                var drag = GameUi.Find(row, "DragObject", 36);
                if (drag == null || drag.childCount < 4 || drag[3] == null) continue;
                var budget = 30;
                var name = FirstText(drag[3], ref budget);
                if (name.Length < 4) continue;
                foreach (var n in _notes)
                {
                    if (n.Match.Length < 4) continue;
                    if (n.Match.IndexOf(name, StringComparison.OrdinalIgnoreCase) < 0 && name.IndexOf(n.Match, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    found.Add((n, cb.x, rb.y, cb.width, rb.height));
                    sig += n.Num + ":" + (int)rb.y + ";";
                    break;
                }
            }
        }
        if (sig == _marksSig) return;
        _marksSig = sig;
        _marks.Clear();
        foreach (var (n, rx, ry, rw, rh) in found)
        {
            var bar = new VisualElement { pickingMode = PickingMode.Ignore };
            bar.style.position = Position.Absolute;
            bar.style.left = rx - 5; bar.style.top = ry; bar.style.width = 4; bar.style.height = rh;
            bar.style.backgroundColor = n.Col;
            _marks.Add(bar);
            var line = new VisualElement { pickingMode = PickingMode.Ignore };
            line.style.position = Position.Absolute;
            line.style.left = rx; line.style.top = ry; line.style.width = rw; line.style.height = rh;
            var c = new Color(n.Col.r, n.Col.g, n.Col.b, 0.45f);
            line.style.borderTopWidth = 1; line.style.borderBottomWidth = 1;
            line.style.borderTopColor = c; line.style.borderBottomColor = c;
            _marks.Add(line);
            var b = Bubble(n, 16f);
            b.style.position = Position.Absolute;
            b.style.left = rx - 23; b.style.top = ry + (rh - 16f) / 2f;
            _marks.Add(b);
        }
    }

    /// <summary>Premier texte non vide sous cet élément (parcours borné par `budget`).</summary>
    static string FirstText(VisualElement e, ref int budget)
    {
        if (budget-- <= 0) return "";
        var te = e.TryCast<TextElement>();
        if (te != null && !string.IsNullOrWhiteSpace(te.text)) return te.text.Trim();
        var n = e.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = e[i];
            if (c == null) continue;
            var s = FirstText(c, ref budget);
            if (s.Length > 0) return s;
        }
        return "";
    }

    void DetachMarge()
    {
        if (_marge == null && _marks == null) return;
        _marge?.RemoveFromHierarchy();
        _marks?.RemoveFromHierarchy();
        _marge = null; _marks = null; _mView = null; _mData = null; _marksSig = "";
    }

    // ---------- construction ----------

    bool Rebuild()
    {
        try
        {
            if (_layer == null) return false;
            _layer.Clear();
            var d = _data;
            // Notre barre, sous celles du jeu : les écrans de FM Immersion, le club et la date du relevé.
            var bar = Affiche.Row();
            bar.style.backgroundColor = Direct.Glass;
            bar.style.borderBottomWidth = 1; bar.style.borderBottomColor = Direct.Edge;
            bar.style.flexShrink = 0;
            bar.style.height = 30;
            Affiche.Pad(bar, 18, 0);
            if (d != null)
                foreach (var (id, label) in new[] { ("today", d.Ui.Tabs.Home), ("gazette", d.Ui.Tabs.Gazette), ("breaking", d.Ui.Tabs.Breaking) })
                    bar.Add(_tab == id
                        ? Direct.SkewButton(label, 22, Direct.White, Direct.Ink, () => Go(id), e => Fail("clic", e))
                        : Direct.TextButton(label, 15, new Color(1f, 1f, 1f, 0.7f), () => Go(id), e => Fail("clic", e)));
            var gap = new VisualElement();
            gap.style.flexGrow = 1;
            bar.Add(gap);
            if (d != null && d.Sub.Length > 0)
            {
                var sub = Direct.T(d.Sub, 14, new Color(1f, 1f, 1f, 0.8f));
                sub.style.marginRight = 18;
                bar.Add(sub);
            }
            bar.Add(Direct.TextButton(d?.Ui.GameView.Length > 0 ? d.Ui.GameView : "Vue du jeu", 14, new Color(1f, 1f, 1f, 0.7f), () => View(true), e => Fail("clic", e)));
            _layer.Add(bar);

            if (d == null)
            {
                var wait = Affiche.Text("Ouvre FM Immersion sur ton PC : il prépare ici ton jour de match, la gazette et les dépêches.", 18, Affiche.Text_);
                wait.style.marginLeft = 48; wait.style.marginTop = 48;
                _layer.Add(wait);
                return true;
            }

            switch (_tab)
            {
                case "gazette": GazetteTab(Column(), d); break;
                case "breaking": BreakingTab(Column(), d); break;
                default: Home(d); break;
            }
            return true;
        }
        catch (Exception e)
        {
            // Page incomplète : on la retire de la vue et on remontre le contenu du jeu.
            Fail("construction", e);
            try
            {
                ShowGame();
                _game = true;
                if (_layer != null) _layer.style.display = DisplayStyle.None;
                if (_back != null) _back.style.display = DisplayStyle.Flex;
            }
            catch { }
            return false;
        }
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
        c.style.width = new Length(64, LengthUnit.Percent);
        c.style.minWidth = 560;
        c.style.marginTop = 24;
        _layer!.Add(c);
        return c;
    }

    // ---------- accueil « Jour de match » ----------

    void Home(TodayData d)
    {
        var m = d.Match;
        var p = d.Poster;

        // Le centre, dense, et la marge de l'adjoint à droite de notre case.
        var split = Affiche.Row();
        split.style.alignItems = Align.Stretch;
        split.style.flexGrow = 1; split.style.flexShrink = 1; split.style.flexBasis = 0;
        _layer!.Add(split);
        var main = new VisualElement();
        main.style.flexGrow = 1; main.style.flexShrink = 1; main.style.flexBasis = 0;
        main.style.overflow = Overflow.Hidden;
        split.Add(main);
        var marge = MargeBox(d, "", out var mb);
        marge.style.width = MargeW - 40f; marge.style.flexShrink = 0;
        var pn = new List<Note>();
        foreach (var it in d.Brief.Items)
        {
            if (pn.Count >= 8) break;
            var (nh, nbody) = Split(it.Text);
            pn.Add(new Note { Col = ToneCol(it.Tone), Head = nh, Body = nbody });
        }
        if (pn.Count == 0) mb.Add(Affiche.Text(d.Brief.Empty, 12, MargeText));
        foreach (var n in pn) mb.Add(NoteRow(n));
        if (d.Scout != null && d.Scout.Players.Count > 0)
        {
            mb.Add(Section(d.Scout.Title));
            var ns = 0;
            foreach (var pl in d.Scout.Players)
            {
                if (ns++ >= 6) break;
                mb.Add(NoteRow(new Note { Col = ToneCol(pl.Tone), Head = pl.Name, Face = pl.Face,
                    Body = (pl.Pos.Length > 0 ? pl.Pos + " · " : "") + (pl.Sub.Length > 0 ? pl.Sub + " · " : "") + pl.Line }));
            }
        }
        MargeFoot(marge, d);
        split.Add(marge);

        // L'en-tête : le match sur deux lignes serrées.
        var hero = Affiche.Row();
        hero.style.alignItems = Align.Stretch;
        hero.style.flexShrink = 0;
        hero.style.paddingLeft = 12; hero.style.paddingRight = 10; hero.style.paddingTop = 6; hero.style.paddingBottom = 6;
        main.Add(hero);

        var left = new VisualElement();
        left.style.flexShrink = 0;
        left.style.paddingRight = 16;
        left.style.justifyContent = Justify.Center;
        left.style.overflow = Overflow.Hidden;
        hero.Add(left);
        if (m != null)
        {
            // Notre club en ambre, l'adversaire en blanc, dans l'ordre domicile puis extérieur.
            var sep = m.Headline.IndexOf(" – ", StringComparison.Ordinal);
            var top = p?.Top.Length > 0 ? p.Top : sep > 0 ? m.Headline[..sep] : m.Headline;
            var bottom = p?.Bottom.Length > 0 ? p.Bottom : sep > 0 ? m.Headline[(sep + 3)..] : "";
            var mineTop = p != null && p.Mine == "top";
            var size = 28f;
            left.Add(Direct.T(top, size, mineTop ? Affiche.Amber : Direct.White));
            if (bottom.Length > 0)
            {
                var t2 = Direct.T(bottom, size, mineTop ? Direct.White : Affiche.Amber);
                t2.style.marginTop = -size * 0.2f;
                left.Add(t2);
            }
            var when = m.When;
            if (p != null) foreach (var c in p.Chips) when += (when.Length > 0 ? "  ·  " : "") + c;
            if (when.Length > 0) left.Add(Spaced(Affiche.Text(when, 12, Affiche.Soft), 2));
        }
        else
        {
            var t = Direct.T(d.Ui.MatchEmpty, 26, Direct.White);
            t.style.whiteSpace = WhiteSpace.Normal;
            left.Add(t);
        }

        // Quatre colonnes serrées : la compo, la gazette, les dépêches, l'avant-match.
        var cards = Affiche.Row();
        cards.style.alignItems = Align.Stretch;
        cards.style.flexGrow = 1; cards.style.flexShrink = 1; cards.style.flexBasis = 0;
        cards.style.paddingLeft = 10; cards.style.paddingRight = 10; cards.style.paddingBottom = 8;
        main.Add(cards);

        var sq = d.Squad;
        if (sq != null && sq.Players.Count > 0)
        {
            var scard = Direct.GlassCard(sq.Title, out var sc);
            scard.style.marginRight = 8;
            Affiche.Pad(sc, 8, 6);
            foreach (var pl in sq.Players)
            {
                var chip = Direct.Chip(Faces.Get(pl.Face), pl.Name, pl.Pos, pl.Line,
                    pl.Tone == "info" ? Affiche.Soft : Affiche.Tone(pl.Tone), pl.Num, 40f);
                chip.style.flexGrow = 0; chip.style.flexShrink = 0; chip.style.flexBasis = new StyleLength(StyleKeyword.Auto);
                chip.style.marginBottom = 3;
                sc.Add(chip);
            }
            cards.Add(scard);
        }

        var g = d.Gazette;
        var gcard = Direct.GlassCard(g?.Label ?? d.Ui.Tabs.Gazette, out var gc);
        gcard.style.marginRight = 8;
        Affiche.Pad(gc, 10, 6);
        if (g == null) gc.Add(Affiche.Text(d.Ui.GazetteEmpty, 13, Affiche.Soft));
        else
        {
            var gt = Direct.T(g.Title, 22, Direct.White);
            gt.style.whiteSpace = WhiteSpace.Normal;
            gc.Add(gt);
            if (g.Lede.Length > 0) gc.Add(Spaced(Affiche.Text(g.Lede, 12, Affiche.Soft), 2));
            // Les autres articles du numéro, titre et premières lignes : on lit la gazette sans changer d'onglet.
            var ns = 0;
            foreach (var s in g.Stories)
            {
                if (s.Title == g.Title || ns++ >= 5) continue;
                var st = Affiche.Text(s.Title, 13, Direct.White, true);
                st.style.marginTop = 7; st.style.paddingTop = 5;
                st.style.borderTopWidth = 1; st.style.borderTopColor = Direct.Edge;
                gc.Add(st);
                if (s.Body.Length > 0) gc.Add(Affiche.Text(s.Body.Length > 170 ? s.Body[..170].TrimEnd() + "…" : s.Body, 12, Affiche.Soft));
            }
            if (ns == 0) foreach (var o in g.Others) gc.Add(Spaced(Affiche.Text("· " + o, 12, Affiche.Soft), 3));
            gc.Add(Spaced(Direct.SkewButton(d.Ui.Tabs.Gazette + " »", 22, Affiche.Amber, Direct.Ink, () => Go("gazette"), e => Fail("clic", e)), 6));
        }
        cards.Add(gcard);

        var bcard = Direct.GlassCard(d.Breaking.Title, out var bc);
        bcard.style.marginRight = 8;
        Affiche.Pad(bc, 10, 6);
        if (d.Breaking.Items.Count == 0) bc.Add(Affiche.Text(d.Breaking.Empty, 13, Affiche.Soft));
        var nb = 0;
        foreach (var n in d.Breaking.Items)
        {
            if (nb++ >= 5) break;
            var top = Affiche.Row();
            if (nb > 1) { top.style.marginTop = 6; top.style.paddingTop = 5; top.style.borderTopWidth = 1; top.style.borderTopColor = Direct.Edge; }
            var tag = Direct.T(n.Tag, 12, n.Tone == "bad" ? Affiche.Red : n.Tone == "good" ? Affiche.Green : Affiche.Amber);
            tag.style.marginRight = 8;
            top.Add(tag);
            top.Add(Affiche.Text(n.Date, 11, Affiche.Soft));
            bc.Add(top);
            bc.Add(Affiche.Text(n.Title, 13, Direct.White, true));
            if (n.Body.Length > 0) bc.Add(Affiche.Text(n.Body.Length > 150 ? n.Body[..150].TrimEnd() + "…" : n.Body, 12, Affiche.Soft));
        }
        cards.Add(bcard);

        var mcard = Direct.GlassCard(d.Ui.Tabs.Match, out var mc);
        Affiche.Pad(mc, 10, 6);
        if (m == null) mc.Add(Affiche.Text(d.Ui.MatchEmpty, 13, Affiche.Soft));
        else
        {
            foreach (var r in m.Rows)
            {
                var row = Affiche.Row();
                row.style.alignItems = Align.FlexStart;
                row.style.marginBottom = 3; row.style.paddingBottom = 3;
                row.style.borderBottomWidth = 1; row.style.borderBottomColor = Direct.Edge;
                var l = Affiche.Text(r.Label, 12, Affiche.Soft);
                l.style.width = new Length(36, LengthUnit.Percent);
                l.style.flexShrink = 0;
                row.Add(l);
                var v = Affiche.Text(r.Value, 12, Direct.White, true);
                v.style.flexShrink = 1;
                row.Add(v);
                mc.Add(row);
            }
            if (m.Threat.Length > 0)
            {
                var q = Affiche.Text("« " + m.Threat + " »", 12, Direct.White);
                q.style.unityFontStyleAndWeight = FontStyle.Italic;
                q.style.marginTop = 4; q.style.paddingLeft = 8;
                q.style.borderLeftWidth = 3; q.style.borderLeftColor = Direct.Red;
                mc.Add(q);
            }
        }
        cards.Add(mcard);
    }

    static T Spaced<T>(T e, float top) where T : VisualElement
    {
        e.style.marginTop = top;
        return e;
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
        if (_errors >= 20)
        {
            _stopped = true;
            Restore();
            Plugin.Log.LogError("Aujourd'hui : trop d'erreurs, panneau arrêté et écrans du jeu remis d'origine.");
        }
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
    public TodaySquad? Squad { get; init; }
    public TodayScout? Scout { get; init; }
    /// <summary>« Le Temps » (0.13.0, facultatif) : la partie sur une ligne de jours.</summary>
    [JsonPropertyName("time")] public TimeData? Temps { get; set; }
    /// <summary>« Rentre-t-il chez nous ? » (0.14.0, facultatif) : les joueurs suivis jugés pour le projet et l'identité du club.</summary>
    public TodayUi Ui { get; init; } = new();

    const int MaxItems = 8, MaxOthers = 3, MaxStories = 6, MaxBreaking = 5, MaxRows = 8;
    static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Le texte du fichier, tel qu'écrit par l'appli : les vues rechargeables y lisent leurs propres blocs (Vues.cs).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Raw { get; private set; } = "";

    internal static TodayData? Parse(string text)
    {
        var d = JsonSerializer.Deserialize<TodayData>(text, Opts);
        if (d != null) d.Raw = text;
        if (d == null || (d.Format != "fmi-aujourdhui/1" && d.Format != "fmi-aujourdhui/2") || string.IsNullOrEmpty(d.Key)) return null;
        // Bornes : le panneau n'a pas d'ascenseur, il doit tenir à l'écran.
        Cap(d.Brief.Items, MaxItems);
        if (d.Gazette != null) { Cap(d.Gazette.Others, MaxOthers); Cap(d.Gazette.Stories, MaxStories); }
        Cap(d.Breaking.Items, MaxBreaking);
        if (d.Match != null) Cap(d.Match.Rows, MaxRows);
        if (d.Poster != null) Cap(d.Poster.Chips, 4);
        if (d.Squad != null) Cap(d.Squad.Players, 11);
        if (d.Scout != null) Cap(d.Scout.Players, 10);
        if (d.Temps != null && !d.Temps.Valid()) d.Temps = null;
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

// Le onze pour l'écran Effectif du jeu (0.11.0, facultatif) : poste, nom, verdict de l'adjoint, photo.
sealed class TodaySquad
{
    public string Title { get; init; } = "Ton onze";
    public List<TodaySquadPlayer> Players { get; init; } = new();
}

sealed class TodaySquadPlayer
{
    public string Pos { get; init; } = "";
    public string Name { get; init; } = "";
    public string Line { get; init; } = "";
    public string Tone { get; init; } = "info";
    /// <summary>Chemin d'une image du PC du joueur (pack de visages), ou vide.</summary>
    public string Face { get; init; } = "";
    /// <summary>Numéro de maillot (0.12.0, 0 : inconnu).</summary>
    public int Num { get; init; }
}

// Le repérage pour l'écran Recrutement du jeu (0.12.0, facultatif) : les joueurs suivis dans FM Immersion.
sealed class TodayScout
{
    public string Title { get; init; } = "Le marché du coach";
    public List<TodayScoutPlayer> Players { get; init; } = new();
}

sealed class TodayScoutPlayer
{
    public string Name { get; init; } = "";
    public string Pos { get; init; } = "";
    public string Sub { get; init; } = "";
    public string Line { get; init; } = "";
    public string Tone { get; init; } = "info";
    public string Face { get; init; } = "";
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
    public string GameView { get; init; } = "Vue du jeu";
    public string Margin { get; init; } = "La marge de ton adjoint";
    public string Scout { get; init; } = "Le marché du coach";
}
