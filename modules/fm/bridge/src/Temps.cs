extern alias UnityCore;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// « Le Temps » (prototype, 0.13.0) : FM27 rangé sur une ligne de jours au lieu de menus. La vue prend toute la place
// sous la barre du haut du jeu quand on est sur le Portail : en colonnes les jours (aujourd'hui marqué), en lignes les
// matchs, chaque joueur (minutes jouées, forme et rythme du jour, ce qui l'attend), les échéances, l'argent, le
// classement, la gazette ; en bas, le moment choisi (un match ou un joueur).
//
// - Lecture seule : tout est écrit par FM Immersion dans le bloc « time » de fmimmersion-aujourdhui.json, déjà rédigé.
//   Le plugin dessine, il ne calcule rien et ne change rien dans la partie.
// - Seul geste vers le jeu, sur clic du joueur : le « passage » vers un écran de FM27 (Effectif, Recrutement, Club) et
//   le retour. C'est un clic simulé sur le bouton du menu du jeu, rien d'autre ; s'il ne prend pas, on le dit et le menu
//   du jeu reste là. Le journal note la méthode qui a marché et le temps pris : c'est l'essai n° 1 du prototype.
// - F9 retire la vue (jeu d'origine). Erreur : la vue est retirée et le jeu reste tel quel.
// - Essai n° 2 : le coût par image est mesuré par Meter (réglage SkinMesure), la construction est chronométrée.
public class TempsWindow : MonoBehaviour
{
    public TempsWindow(IntPtr p) : base(p) { }

    /// <summary>La vue tient-elle le Portail ? (TodayWindow n'y pose alors plus rien.)</summary>
    internal static bool Owns(TodayData? d) => d?.Temps != null && d.Temps.Days > 0 && d.Temps.Players.Count > 0;

    static readonly Color Bg = new(0.043f, 0.059f, 0.078f, 1f);        // #0B0F14
    static readonly Color BgAlt = new(0.059f, 0.078f, 0.102f, 1f);     // #0F141A
    static readonly Color BarBg = new(0.027f, 0.039f, 0.055f, 1f);     // #070A0E
    static readonly Color Rule = new(0.094f, 0.122f, 0.153f, 1f);      // #181F27
    static readonly Color Ink = new(0.847f, 0.871f, 0.902f, 1f);       // #D8DEE6
    static readonly Color White = new(0.95f, 0.957f, 0.969f, 1f);      // #F2F4F7
    static readonly Color Soft = new(0.553f, 0.592f, 0.639f, 1f);      // #8D97A3
    static readonly Color Dim = new(0.33f, 0.37f, 0.42f, 1f);
    static readonly Color Amber = new(1f, 0.71f, 0.278f, 1f);          // #FFB547
    static readonly Color AmberBg = new(1f, 0.71f, 0.278f, 0.10f);
    static readonly Color Green = new(0.247f, 0.749f, 0.498f, 1f);     // #3FBF7F
    static readonly Color Red = new(0.878f, 0.322f, 0.322f, 1f);       // #E05252
    static readonly Color Blue = new(0.294f, 0.471f, 0.761f, 1f);      // #4B78C2
    static readonly Color BlueBar = new(0.2f, 0.36f, 0.66f, 1f);
    static readonly Color Clear = new(0f, 0f, 0f, 0f);

    const float LabelW = 232f, BarH = 30f, RulerH = 24f, MatchH = 36f, RowH = 19f, LaneH = 19f, DockH = 252f;

    VisualElement? _layer, _dock, _pill;
    TodayData? _shown;
    int _facesRev;
    float _w, _h, _scanAt;
    string _sel = "match";
    int _selAt = -1;
    string _notice = "";
    bool _stopped;
    int _errors;

    void Update()
    {
        if (_stopped) return;
        var t0 = Meter.Start();
        try
        {
            GoTick();
            if (Time.unscaledTime < _scanAt) return;
            _scanAt = Time.unscaledTime + 0.25f;
            var d = TodayWindow.Current;
            if (!Skin.On || !Owns(d)) { Detach(); DropPill(); return; }
            var root = GameUi.Root();
            var body = root == null ? null : GameUi.Child(root, "MenuBody");
            var screen = body != null && body.childCount > 0 ? body[0] : null;
            var match = root == null ? null : GameUi.Child(root, "MenuBodyMatch");
            // La vue en lignes vit sous l'Effectif : l'écran du jeu d'abord, la vue sur clic de la pastille.
            var onSquad = screen != null && screen.name == "SquadScreen" && (match == null || match.childCount == 0);
            if (!onSquad) { Open = false; Detach(); DropPill(); return; }
            if (!Open) { Detach(); Pill(root, body, !Ecrans.EffectifCovering); return; }
            DropPill();
            // Place : sous la barre du menu du jeu, par-dessus sa barre secondaire et le Portail.
            var title = GameUi.Child(root!, "MenuTitle");
            var second = title == null ? null : GameUi.Find(title, "SecondaryNavigationBar", 0);
            var rb = root!.worldBound;
            var top = second != null && second.worldBound.height > 1f ? second.worldBound.y : body!.worldBound.y;
            var w = rb.width;
            var h = rb.y + rb.height - top;
            var redraw = _layer == null || _layer.panel == null || !ReferenceEquals(_shown, d) || Math.Abs(w - _w) > 1f || Math.Abs(h - _h) > 1f || _facesRev != Faces.Revision;
            if (!redraw) return;
            if (title != null)
            {
                var buttons = GameUi.Find(title, "ManagingClubButtons", 0);
                var sample = buttons == null ? null : GameUi.Find(buttons, "text", 0);
                if (sample != null) Affiche.FontSource = sample;
            }
            var sw = Stopwatch.StartNew();
            Detach();
            _w = w; _h = h; _shown = d; _facesRev = Faces.Revision;
            var layer = new VisualElement { name = "FMImmersionTemps", pickingMode = PickingMode.Position };
            layer.style.position = Position.Absolute;
            layer.style.left = 0; layer.style.top = top - rb.y; layer.style.width = w; layer.style.height = h;
            layer.style.backgroundColor = Bg;
            layer.style.overflow = Overflow.Hidden;
            Build(layer, d!, d!.Temps!);
            root.Insert(Math.Min(root.IndexOf(body!) + 1, root.childCount), layer);
            _layer = layer;
            sw.Stop();
            if (!_logged || sw.ElapsedMilliseconds > 30)
                Plugin.Log.LogInfo($"Le Temps : vue construite en {sw.Elapsed.TotalMilliseconds:0.0} ms ({Count(layer)} éléments, {d.Temps!.Players.Count} joueurs, {d.Temps.Days} jours, {w:0}×{h:0}).");
            _logged = true;
        }
        catch (Exception e) { Detach(); Fail(e); }
        finally { Meter.Stop(t0); }
    }

    bool _logged;

    static int Count(VisualElement e)
    {
        var n = 1;
        for (var i = 0; i < e.childCount; i++) n += Count(e[i]);
        return n;
    }

    void Detach()
    {
        if (_layer != null) { try { _layer.RemoveFromHierarchy(); } catch { } }
        _layer = null; _dock = null; _shown = null;
    }

    void Fail(Exception e)
    {
        _errors++;
        Plugin.Log.LogWarning($"Le Temps : erreur {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10)
        {
            _stopped = true;
            DropPill();
            Plugin.Log.LogError("Le Temps : trop d'erreurs, vue arrêtée, le jeu reste d'origine.");
        }
    }

    // ---------- dessin ----------

    static VisualElement Box(float x, float y, float w, float h, Color c)
    {
        var b = new VisualElement { pickingMode = PickingMode.Ignore };
        b.style.position = Position.Absolute;
        b.style.left = x; b.style.top = y; b.style.width = w; b.style.height = h;
        b.style.backgroundColor = c;
        return b;
    }

    static Label Txt(string t, float x, float y, float w, float h, int size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft)
    {
        var l = Affiche.Text(t, size, c, bold);
        l.pickingMode = PickingMode.Ignore;
        l.style.position = Position.Absolute;
        l.style.left = x; l.style.top = y; l.style.width = w; l.style.height = h;
        l.style.whiteSpace = WhiteSpace.NoWrap;
        l.style.overflow = Overflow.Hidden;
        l.style.unityTextAlign = align;
        return l;
    }

    static Label Cap(string t, float x, float y, float w, float h, Color c)
    {
        var l = Txt(t.ToUpperInvariant(), x, y, w, h, 10, c, true);
        l.style.letterSpacing = 2;
        return l;
    }

    static Color ToneCol(string tone) => tone switch { "bad" => Red, "warn" => Amber, "good" => Green, _ => Blue };
    static Color Level(int v, int low, int mid) => v < 0 ? Dim : v < low ? Red : v < mid ? Amber : Ink;

    void Build(VisualElement L, TodayData d, TimeData t)
    {
        var ui = t.Ui;
        var dw = (_w - LabelW) / t.Days;
        float X(int day) => LabelW + day * dw;
        var lanes = t.Lanes.Count;
        var rows = Math.Min(t.Players.Count, Math.Max(4, (int)((_h - BarH - RulerH - MatchH - lanes * LaneH - DockH - 6f) / RowH)));
        var gridTop = BarH + RulerH;
        var playersTop = gridTop + MatchH;
        var lanesTop = playersTop + rows * RowH;
        var dockTop = lanesTop + lanes * LaneH + 4f;

        // Colonnes : fins de semaine en fond léger, aujourd'hui en ambre sur toute la hauteur de la grille.
        foreach (var we in t.Weekend) if (we >= 0 && we < t.Days) L.Add(Box(X(we), BarH, dw, dockTop - BarH, new Color(1f, 1f, 1f, 0.018f)));
        L.Add(Box(X(t.Today), BarH, dw, dockTop - BarH, AmberBg));
        L.Add(Box(X(t.Today), BarH, 2, dockTop - BarH, Amber));

        // Barre du haut : club, date, zooms, passages vers FM27.
        L.Add(Box(0, 0, _w, BarH, BarBg));
        L.Add(Box(0, BarH - 1, _w, 1, Rule));
        var club = Txt(t.Club.ToUpperInvariant(), 12, 0, 220, BarH, 14, White, true);
        if (Affiche.FontSource != null) club.style.unityFontDefinition = Affiche.FontSource.resolvedStyle.unityFontDefinition;
        L.Add(club);
        var clubW = Math.Min(220f, 14f + t.Club.Length * 9.5f);
        L.Add(Txt(t.Date, 12 + clubW, 0, 380, BarH, 12, Soft));
        var zx = 12 + clubW + 390f;
        for (var i = 0; i < ui.Zooms.Count; i++)
        {
            var on = i == 2;
            var zw = 26f + ui.Zooms[i].Length * 7.6f;
            var z = Txt(ui.Zooms[i].ToUpperInvariant(), zx, 5, zw, BarH - 10, 10, on ? Bg : Soft, true, TextAnchor.MiddleCenter);
            z.style.letterSpacing = 1.5f;
            z.style.backgroundColor = on ? Amber : Clear;
            Affiche.Border(z, on ? Amber : Rule, 1);
            if (!on)
            {
                z.pickingMode = PickingMode.Position;
                z.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Say(ui.ZoomSoon)));
            }
            L.Add(z);
            zx += zw - 1;
        }
        _noticeLabel = Txt(_notice, zx + 16, 0, 520, BarH, 11, Amber);
        L.Add(_noticeLabel);
        // À droite : les passages vers les écrans de FM27 que la vue ne remplace pas encore.
        var gx = _w - 12f;
        void GoBtn(string label, string button)
        {
            var bw = 22f + label.Length * 7.2f;
            gx -= bw;
            var b = Txt(label, gx, 5, bw, BarH - 10, 11, Ink, false, TextAnchor.MiddleCenter);
            Affiche.Border(b, new Color(1f, 1f, 1f, 0.22f), 1);
            b.pickingMode = PickingMode.Position;
            b.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { Open = false; _scanAt = 0f; }));
            L.Add(b);
            gx -= 6f;
        }
        GoBtn(ui.Go.Title + " · " + ui.Go.Squad, "");
        gx -= 12f;
        var f9w = 12f + ui.Go.Original.Length * 6.4f;
        L.Add(Txt(ui.Go.Original, gx - f9w, 0, f9w, BarH, 11, Dim, false, TextAnchor.MiddleRight));

        // Règle des jours.
        L.Add(Txt(ui.Past, 12, BarH, 100, RulerH / 2, 9, Dim));
        L.Add(Txt(ui.Future, 12, BarH + RulerH / 2 - 1, 100, RulerH / 2, 9, Dim));
        foreach (var m in t.Months) if (m.Day >= 0 && m.Day < t.Days) L.Add(Cap(m.Label, X(m.Day) + 4, BarH, 220, 10, Dim));
        for (var i = 0; i < t.Days && i < t.DayLabels.Count; i++)
        {
            var today = i == t.Today;
            var lab = Txt(t.DayLabels[i], X(i), BarH + 10, dw, RulerH - 10, 10, today ? Bg : i < t.Today ? Dim : Soft, today, TextAnchor.MiddleCenter);
            if (today) lab.style.backgroundColor = Amber;
            L.Add(lab);
        }
        L.Add(Box(0, gridTop - 1, _w, 1, Rule));

        // Matchs.
        L.Add(Cap(ui.Matches, 12, gridTop, LabelW - 12, MatchH, Soft));
        for (var i = 0; i < t.Matches.Count; i++)
        {
            var m = t.Matches[i];
            if (m.Day < 0 || m.Day >= t.Days) continue;
            // Un match prend la place jusqu'au match suivant (trois jours au plus) : le nom n'est jamais coupé court.
            var next = i + 1 < t.Matches.Count ? t.Matches[i + 1].Day : t.Days;
            var span = Math.Max(1, Math.Min(3, next - m.Day));
            var w = span * dw - 4f;
            var c = m.Tone switch { "good" => Green, "bad" => Red, "warn" => Amber, "next" => Amber, _ => Soft };
            var selected = _sel == "match" && (_selAt == i || (_selAt < 0 && m.Tone == "next"));
            var card = Box(X(m.Day) + 2, gridTop + 3, w, MatchH - 6, selected ? new Color(1f, 0.71f, 0.278f, 0.16f) : BgAlt);
            Affiche.Border(card, selected ? Amber : Rule, 1);
            card.style.borderLeftWidth = 3; card.style.borderLeftColor = c;
            card.pickingMode = PickingMode.Position;
            var at = i;
            card.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select("match", at)));
            card.Add(Txt(m.Title, 6, 0, w - 10, 16, 12, White, true));
            card.Add(Txt(m.Sub, 6, 14, w - 10, 14, 10, Soft));
            L.Add(card);
        }
        L.Add(Box(0, playersTop - 1, _w, 1, Rule));

        // Joueurs : une ligne chacun.
        for (var r = 0; r < rows; r++)
        {
            var p = t.Players[r];
            var y = playersTop + r * RowH;
            var selected = _sel == "player" && _selAt == r;
            var row = Box(0, y, _w, RowH, selected ? new Color(1f, 0.71f, 0.278f, 0.10f) : r % 2 == 1 ? new Color(1f, 1f, 1f, 0.016f) : Clear);
            row.pickingMode = PickingMode.Position;
            var at = r;
            row.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select("player", at)));
            L.Add(row);
            var face = Box(10, y + 1, RowH - 2, RowH - 2, BgAlt);
            var tex = Faces.Get(p.Face);
            if (tex != null)
            {
                face.style.backgroundImage = new StyleBackground(tex);
                face.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            }
            L.Add(face);
            if (p.Num > 0) L.Add(Txt(p.Num.ToString(), 30, y, 20, RowH, 10, Dim, false, TextAnchor.MiddleRight));
            L.Add(Txt(p.Name, 56, y, 118, RowH, 12, p.Starter ? White : Ink, p.Starter));
            L.Add(Txt(p.Pos, 174, y, 38, RowH, 10, Soft));
            if (p.Age > 0) L.Add(Txt(p.Age.ToString(), 210, y, 18, RowH, 10, Dim, false, TextAnchor.MiddleRight));
            // Passé : minutes jouées, match par match.
            foreach (var m in p.Mins)
            {
                if (m.Day < 0 || m.Day >= t.Today) continue;
                var bw = Math.Max(2f, (dw - 26f) * Math.Min(90, m.Min) / 90f);
                L.Add(Box(X(m.Day) + 3, y + 5, bw, RowH - 10, BlueBar));
                L.Add(Txt(m.Min + "'", X(m.Day) + 5 + bw, y, 26, RowH, 10, Soft));
            }
            // Blessure : hachure rouge du jour jusqu'au retour.
            if (p.Out != null && p.Out.To > p.Out.From)
                L.Add(Box(X(p.Out.From) + dw, y + 7, (p.Out.To - p.Out.From) * dw, RowH - 14, new Color(0.878f, 0.322f, 0.322f, 0.35f)));
            // Aujourd'hui : forme et rythme ; puis ce qui l'attend.
            var tx = X(t.Today) + 4;
            L.Add(Txt(p.Cond >= 0 ? p.Cond.ToString() : "–", tx, y, 24, RowH, 11, Level(p.Cond, 80, 90), true, TextAnchor.MiddleRight));
            L.Add(Txt(p.Sharp >= 0 ? p.Sharp.ToString() : "–", tx + 26, y, 24, RowH, 11, Level(p.Sharp, 60, 80), true, TextAnchor.MiddleRight));
            if (p.Note.Length > 0)
            {
                var c = ToneCol(p.Tone);
                var nx = Math.Max(X(t.Today) + dw + 4, tx + 56);
                L.Add(Box(nx, y + 3, 2, RowH - 6, c));
                L.Add(Txt(p.Note, nx + 6, y, _w - nx - 12, RowH, 11, p.Tone == "info" ? Soft : c));
            }
        }
        L.Add(Box(0, lanesTop, _w, 1, Rule));

        // Échéances, argent, classement, gazette.
        for (var i = 0; i < lanes; i++)
        {
            var lane = t.Lanes[i];
            var y = lanesTop + i * LaneH;
            L.Add(Cap(lane.Label, 12, y, LabelW - 12, LaneH, Soft));
            foreach (var it in lane.Items)
            {
                if (it.Day < 0 || it.Day >= t.Days) continue;
                var c = it.Tone == "info" ? Ink : ToneCol(it.Tone);
                if (it.Right) L.Add(Txt(it.Text + " ›", LabelW, y, _w - LabelW - 10, LaneH, 11, c, false, TextAnchor.MiddleRight));
                else
                {
                    L.Add(Box(X(it.Day) + 3, y + 7, 5, 5, c));
                    L.Add(Txt(it.Text, X(it.Day) + 12, y, _w - X(it.Day) - 20, LaneH, 11, c));
                }
            }
        }

        // Le bas : le moment choisi.
        L.Add(Box(0, dockTop - 2, _w, 2, Amber));
        _dock = new VisualElement();
        _dock.style.position = Position.Absolute;
        _dock.style.left = 0; _dock.style.top = dockTop; _dock.style.width = _w; _dock.style.height = _h - dockTop;
        _dock.style.backgroundColor = BarBg;
        _dock.style.flexDirection = FlexDirection.Row;
        L.Add(_dock);
        Dock(d, t, rows);
    }

    Label? _noticeLabel;

    void Say(string text)
    {
        _notice = text;
        if (_noticeLabel != null) _noticeLabel.text = text;
    }

    void Select(string kind, int at)
    {
        try
        {
            _sel = kind; _selAt = at;
            // On redessine au prochain passage (au plus 0,25 s) : la sélection change un cadre et le bas de l'écran.
            _shown = null;
            _scanAt = 0f;
        }
        catch (Exception e) { Fail(e); }
    }

    static VisualElement Col(float grow, bool rule)
    {
        var c = new VisualElement();
        c.style.flexGrow = grow; c.style.flexShrink = 1; c.style.flexBasis = 0;
        c.style.overflow = Overflow.Hidden;
        Affiche.Pad(c, 14, 10);
        if (rule) { c.style.borderLeftWidth = 1; c.style.borderLeftColor = Rule; }
        return c;
    }

    static Label Head(string t)
    {
        var l = Affiche.Text(t.ToUpperInvariant(), 10, Amber, true);
        l.style.letterSpacing = 2;
        l.style.marginBottom = 6;
        return l;
    }

    static VisualElement Note(string tone, string text)
    {
        var r = new VisualElement();
        r.style.flexDirection = FlexDirection.Row;
        r.style.marginBottom = 5;
        var bar = new VisualElement();
        bar.style.width = 3; bar.style.flexShrink = 0; bar.style.marginRight = 8;
        bar.style.backgroundColor = ToneCol(tone);
        r.Add(bar);
        var l = Affiche.Text(text, 12, Ink);
        l.style.flexGrow = 1; l.style.flexShrink = 1; l.style.flexBasis = 0;
        r.Add(l);
        return r;
    }

    static VisualElement Pair(string label, string value)
    {
        var r = Affiche.Row();
        r.style.height = 18;
        r.style.borderBottomWidth = 1; r.style.borderBottomColor = Rule;
        var a = Affiche.Text(label, 11, Soft);
        a.style.flexGrow = 1; a.style.whiteSpace = WhiteSpace.NoWrap;
        r.Add(a);
        var b = Affiche.Text(value, 12, White, true);
        b.style.whiteSpace = WhiteSpace.NoWrap;
        r.Add(b);
        return r;
    }

    void Dock(TodayData d, TimeData t, int rows)
    {
        var ui = t.Ui;
        var dock = _dock!;
        // 1. Le moment : le match choisi (le prochain par défaut) ou le joueur choisi.
        var a = Col(1.1f, false);
        a.Add(Head(ui.Moment));
        if (_sel == "player" && _selAt >= 0 && _selAt < rows)
        {
            var p = t.Players[_selAt];
            var top = Affiche.Row();
            top.style.alignItems = Align.FlexStart;
            var face = new VisualElement();
            face.style.width = 96; face.style.height = 96; face.style.flexShrink = 0; face.style.marginRight = 12;
            face.style.backgroundColor = BgAlt;
            var tex = Faces.Get(p.Face);
            if (tex != null) { face.style.backgroundImage = new StyleBackground(tex); face.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover); }
            top.Add(face);
            var info = new VisualElement();
            info.style.flexGrow = 1; info.style.flexShrink = 1; info.style.flexBasis = 0;
            info.Add(Affiche.Text(p.Name, 20, White, true));
            info.Add(Affiche.Text(string.Join(" · ", new[] { p.Num > 0 ? "n° " + p.Num : "", p.Pos, p.Age > 0 ? p.Age.ToString() : "" }.Where(s => s.Length > 0)), 12, Soft));
            if (p.Note.Length > 0) { var n = Note(p.Tone, p.Note); n.style.marginTop = 8; info.Add(n); }
            top.Add(info);
            a.Add(top);
            var grid = new VisualElement();
            grid.style.marginTop = 8;
            if (ui.Cols.Count >= 7)
            {
                grid.Add(Pair(ui.Cols[2], p.Cond >= 0 ? p.Cond.ToString() : "–"));
                grid.Add(Pair(ui.Cols[3], p.Sharp >= 0 ? p.Sharp.ToString() : "–"));
                grid.Add(Pair(ui.Cols[4], p.Apps.ToString()));
                grid.Add(Pair(ui.Cols[5], p.Goals.ToString()));
                if (p.Rating.Length > 0) grid.Add(Pair(ui.Cols[6], p.Rating));
            }
            a.Add(grid);
        }
        else
        {
            var at = _selAt >= 0 && _selAt < t.Matches.Count ? _selAt : t.Matches.FindIndex(m => m.Tone == "next");
            var m = at >= 0 ? t.Matches[at] : null;
            var isNext = m != null && m.Tone == "next" && d.Match != null;
            if (m == null) a.Add(Affiche.Text(ui.NoMatch, 12, Soft));
            else if (isNext)
            {
                a.Add(Affiche.Text(d.Match!.Headline, 20, White, true));
                a.Add(Affiche.Text(string.Join(" · ", new[] { d.Match.Tag, d.Match.When }.Where(s => s.Length > 0)), 12, Soft));
                var g = new VisualElement();
                g.style.marginTop = 8;
                foreach (var r in d.Match.Rows.Take(6)) g.Add(Pair(r.Label, r.Value));
                a.Add(g);
                if (d.Match.Threat.Length > 0) { var n = Note("info", d.Match.Threat); n.style.marginTop = 8; a.Add(n); }
            }
            else
            {
                a.Add(Affiche.Text(m.Title, 20, White, true));
                a.Add(Affiche.Text(m.Sub, 12, Soft));
            }
        }
        dock.Add(a);

        // 2. Le onze prévu, chiffres de la saison.
        var b = Col(1.3f, true);
        b.Add(Head(ui.Xi));
        var xi = t.Players.Where(p => p.Starter).Take(11).ToList();
        if (xi.Count == 0) b.Add(Affiche.Text(ui.NoXi, 12, Soft));
        else
        {
            float[] w = { 54, 0, 46, 50, 34, 38, 44 };
            VisualElement Line(string[] cells, bool head, TimePlayer? p)
            {
                var r = Affiche.Row();
                r.style.height = head ? 16 : 18;
                r.style.borderBottomWidth = 1; r.style.borderBottomColor = Rule;
                for (var i = 0; i < cells.Length && i < w.Length; i++)
                {
                    var c = head ? Dim : i == 1 ? White : i == 2 && p != null ? Level(p.Cond, 80, 90) : i == 3 && p != null ? Level(p.Sharp, 60, 80) : Ink;
                    var l = Affiche.Text(head ? cells[i].ToUpperInvariant() : cells[i], head ? 9 : 12, c, !head && i >= 2);
                    l.style.whiteSpace = WhiteSpace.NoWrap;
                    if (i == 1) { l.style.flexGrow = 1; l.style.flexShrink = 1; l.style.flexBasis = 0; l.style.overflow = Overflow.Hidden; }
                    else { l.style.width = w[i]; l.style.flexShrink = 0; if (i >= 2) l.style.unityTextAlign = TextAnchor.MiddleRight; }
                    if (head) l.style.letterSpacing = 1;
                    r.Add(l);
                }
                return r;
            }
            if (ui.Cols.Count >= 7) b.Add(Line(ui.Cols.ToArray(), true, null));
            foreach (var p in xi)
                b.Add(Line(new[] { p.Pos, p.Name, p.Cond >= 0 ? p.Cond.ToString() : "–", p.Sharp >= 0 ? p.Sharp.ToString() : "–", p.Apps.ToString(), p.Goals.ToString(), p.Rating }, false, p));
        }
        dock.Add(b);

        // 3. L'avis de l'adjoint (le briefing du jour).
        var c3 = Col(1.2f, true);
        c3.Add(Head(ui.Decide));
        if (d.Brief.Items.Count == 0) c3.Add(Affiche.Text(d.Brief.Empty, 12, Soft));
        foreach (var it in d.Brief.Items.Take(6)) c3.Add(Note(it.Tone, it.Text));
        dock.Add(c3);

        // 4. Autour : la gazette, puis ce que les bandes disent d'aujourd'hui.
        var e = Col(1.2f, true);
        e.Add(Head(ui.Around));
        if (d.Gazette != null)
        {
            e.Add(Affiche.Text(d.Gazette.Label, 10, Soft));
            var title = Affiche.Text(d.Gazette.Title, 15, White, true);
            title.style.marginBottom = 3;
            e.Add(title);
            var lede = Affiche.Text(d.Gazette.Lede.Length > 210 ? d.Gazette.Lede[..209].TrimEnd() + "…" : d.Gazette.Lede, 12, Ink);
            lede.style.marginBottom = 8;
            e.Add(lede);
        }
        foreach (var lane in t.Lanes)
            foreach (var it in lane.Items.Take(2))
                e.Add(Pair(lane.Label, it.Text));
        var ro = Affiche.Text(ui.ReadOnly, 10, Dim);
        ro.style.marginTop = 8;
        e.Add(ro);
        dock.Add(e);
    }

    // ---------- passage vers un écran de FM27, et retour ----------

    bool _away;
    /// <summary>La vue en lignes est-elle ouverte ? (Depuis l'Effectif : sa pastille, ou le bouton de la table.)</summary>
    internal static bool Open;
    string? _goButton;
    string _goFrom = "";
    int _goStep;
    float _goAt, _goStart;
    static int _goMethod = -1;
    int _goLast;
    static readonly string[] Methods = { "pointeur", "validation", "clic" };

    static string ScreenName()
    {
        var root = GameUi.Root();
        var body = root == null ? null : GameUi.Child(root, "MenuBody");
        return body != null && body.childCount > 0 ? body[0].name ?? "" : "";
    }

    void Go(string button)
    {
        try
        {
            if (_goButton != null) return;
            _goButton = button;
            _goFrom = ScreenName();
            _goStep = 0;
            _goAt = 0f;
            _goStart = Time.unscaledTime;
            Say("");
        }
        catch (Exception e) { Fail(e); }
    }

    void GoTick()
    {
        if (_goButton == null) return;
        var now = Time.unscaledTime;
        if (ScreenName() != _goFrom)
        {
            _goMethod = _goLast;
            Plugin.Log.LogInfo($"Le Temps : passage {_goFrom} → {ScreenName()} par {_goButton} réussi (méthode « {Methods[_goLast]} », {(now - _goStart) * 1000f:0} ms).");
            if (_goButton != "PortalButton") _away = true;
            _goButton = null;
            _scanAt = 0f;
            return;
        }
        if (now < _goAt) return;
        // La méthode qui a déjà marché d'abord, puis les autres.
        var order = _goMethod < 0 ? new[] { 0, 1, 2 } : new[] { _goMethod }.Concat(new[] { 0, 1, 2 }.Where(i => i != _goMethod)).ToArray();
        if (_goStep >= order.Length)
        {
            Plugin.Log.LogWarning($"Le Temps : passage par {_goButton} sans effet (les trois méthodes essayées).");
            Say(TodayWindow.Current?.Temps?.Ui.Go.Failed ?? "");
            _goButton = null;
            return;
        }
        var method = order[_goStep++];
        _goLast = method;
        _goAt = now + 0.7f;
        try
        {
            var root = GameUi.Root();
            var title = root == null ? null : GameUi.Child(root, "MenuTitle");
            var group = title == null ? null : GameUi.Find(title, "ManagingClubButtons", 0);
            var holder = group == null ? null : GameUi.Child(group, _goButton);
            var target = holder == null ? null : GameUi.Find(holder, "buttons-button-navigation-default", 0) ?? holder;
            if (target == null) { Plugin.Log.LogWarning($"Le Temps : bouton {_goButton} introuvable dans le menu du jeu."); _goStep = 99; _goAt = 0f; return; }
            Click.Send(target, method);
        }
        catch (Exception e)
        {
            Plugin.Log.LogWarning($"Le Temps : méthode « {Methods[method]} » impossible ({(e.InnerException ?? e).GetType().Name} {(e.InnerException ?? e).Message}).");
            _goAt = 0f;
        }
    }

    // Après un passage : un petit bouton pour revenir à la vue, posé en bas à gauche de l'écran du jeu.
    void Pill(VisualElement? root, VisualElement? body, bool show)
    {
        if (!show || root == null || body == null) { DropPill(); return; }
        if (_pill != null && _pill.panel != null) return;
        DropPill();
        var ui = TodayWindow.Current?.Temps?.Ui;
        if (ui == null) return;
        var p = Txt(ui.Go.Back, 10, 0, 22f + ui.Go.Back.Length * 7.4f, 26, 12, Bg, true, TextAnchor.MiddleCenter);
        p.name = "FMImmersionRetour";
        p.style.top = new StyleLength(StyleKeyword.Auto);
        p.style.bottom = 40;
        p.style.backgroundColor = Amber;
        p.pickingMode = PickingMode.Position;
        p.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { Open = true; _scanAt = 0f; }));
        root.Insert(Math.Min(root.IndexOf(body) + 1, root.childCount), p);
        _pill = p;
    }

    void DropPill()
    {
        if (_pill != null) { try { _pill.RemoveFromHierarchy(); } catch { } }
        _pill = null;
    }
}

/// <summary>
/// Clic simulé sur un élément de l'interface du jeu, par les événements UI Toolkit eux-mêmes (rien n'est envoyé au
/// moteur du jeu). Par réflexion sur les types d'UI Toolkit : pointeur (appui puis relâché), validation
/// (NavigationSubmitEvent), ou ClickEvent.
/// </summary>
internal static class Click
{
    const BindingFlags Any = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.FlattenHierarchy;

    internal static void Send(VisualElement el, int method)
    {
        var asm = typeof(VisualElement).Assembly;
        switch (method)
        {
            case 0:
                Dispatch(el, Pointer(asm, "PointerDownEvent", el, 1));
                Dispatch(el, Pointer(asm, "PointerUpEvent", el, 0));
                break;
            case 1:
                Dispatch(el, Pooled(asm, "NavigationSubmitEvent", el));
                break;
            default:
                Dispatch(el, Pointer(asm, "ClickEvent", el, 0));
                break;
        }
    }

    static object Pooled(Assembly asm, string name, VisualElement el)
    {
        var type = asm.GetType("UnityEngine.UIElements." + name) ?? throw new MissingMemberException(name);
        MethodInfo? get = null;
        for (var t = type; t != null && get == null; t = t.BaseType)
            get = t.GetMethods(Any | BindingFlags.DeclaredOnly).FirstOrDefault(m => m.Name == "GetPooled" && m.IsStatic && m.GetParameters().Length == 0);
        var ev = (get ?? throw new MissingMemberException(name + ".GetPooled")).Invoke(null, null) ?? throw new InvalidOperationException(name + " vide");
        // La cible : l'élément, vu comme IEventHandler (les interfaces sont des classes dans l'interop).
        var target = Prop(ev.GetType(), "target") ?? throw new MissingMemberException("EventBase.target");
        object handler = el;
        if (!target.PropertyType.IsInstanceOfType(el))
            handler = typeof(Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase).GetMethod("Cast")!.MakeGenericMethod(target.PropertyType).Invoke(el, null)!;
        target.SetValue(ev, handler);
        return ev;
    }

    static object Pointer(Assembly asm, string name, VisualElement el, int pressed)
    {
        var ev = Pooled(asm, name, el);
        var r = el.worldBound;
        Set(ev, "position", Vec(ev, "position", r.x + r.width / 2f, r.y + r.height / 2f));
        Set(ev, "localPosition", Vec(ev, "localPosition", r.width / 2f, r.height / 2f));
        Set(ev, "button", 0);
        Set(ev, "pointerId", 0);
        Set(ev, "clickCount", 1);
        Set(ev, "isPrimary", true);
        Set(ev, "pressedButtons", pressed);
        Set(ev, "pointerType", "mouse");
        return ev;
    }

    static PropertyInfo? Prop(Type type, string name)
    {
        for (var t = type; t != null; t = t.BaseType)
        {
            var p = t.GetProperty(name, Any | BindingFlags.DeclaredOnly);
            if (p != null && p.CanWrite) return p;
        }
        return null;
    }

    static void Set(object ev, string name, object value)
    {
        var p = Prop(ev.GetType(), name);
        if (p == null) return;
        p.SetValue(ev, value);
    }

    static object Vec(object ev, string name, float x, float y)
    {
        var p = Prop(ev.GetType(), name) ?? throw new MissingMemberException(name);
        var ctor = p.PropertyType.GetConstructor(new[] { typeof(float), typeof(float), typeof(float) });
        if (ctor != null) return ctor.Invoke(new object[] { x, y, 0f });
        return p.PropertyType.GetConstructor(new[] { typeof(float), typeof(float) })!.Invoke(new object[] { x, y });
    }

    static void Dispatch(VisualElement el, object ev)
    {
        var send = typeof(VisualElement).GetMethods(Any).FirstOrDefault(m => m.Name == "SendEvent" && m.GetParameters().Length == 1 && m.GetParameters()[0].ParameterType.IsInstanceOfType(ev))
                   ?? throw new MissingMemberException("VisualElement.SendEvent");
        send.Invoke(el, new[] { ev });
    }
}

// Le bloc « time » de fmimmersion-aujourdhui.json (plugin 0.13.0) : tout est déjà rédigé par FM Immersion.
sealed class TimeData
{
    public string Club { get; init; } = "";
    public string Date { get; init; } = "";
    public int Days { get; init; }
    public int Today { get; init; }
    public List<string> DayLabels { get; init; } = new();
    public List<TimeMonth> Months { get; init; } = new();
    public List<int> Weekend { get; init; } = new();
    public List<TimeMatch> Matches { get; init; } = new();
    public List<TimePlayer> Players { get; init; } = new();
    public List<TimeLane> Lanes { get; init; } = new();
    public TimeUi Ui { get; init; } = new();

    /// <summary>Bornes : la vue n'a pas d'ascenseur et ne doit jamais coûter cher à dessiner.</summary>
    internal bool Valid()
    {
        if (Days < 7 || Days > 60 || Today < 0 || Today >= Days) return false;
        if (Players.Count > 30) Players.RemoveRange(30, Players.Count - 30);
        if (Matches.Count > 20) Matches.RemoveRange(20, Matches.Count - 20);
        if (Lanes.Count > 5) Lanes.RemoveRange(5, Lanes.Count - 5);
        foreach (var l in Lanes) if (l.Items.Count > 8) l.Items.RemoveRange(8, l.Items.Count - 8);
        foreach (var p in Players) if (p.Mins.Count > 12) p.Mins.RemoveRange(12, p.Mins.Count - 12);
        return true;
    }
}

sealed class TimeMonth
{
    public int Day { get; init; }
    public string Label { get; init; } = "";
}

sealed class TimeMatch
{
    public int Day { get; init; }
    public string Title { get; init; } = "";
    public string Sub { get; init; } = "";
    public string Tone { get; init; } = "future";
}

sealed class TimePlayer
{
    public int Num { get; init; }
    public string Name { get; init; } = "";
    public string Pos { get; init; } = "";
    public int Age { get; init; }
    public string Face { get; init; } = "";
    public bool Starter { get; init; }
    public int Cond { get; init; } = -1;
    public int Sharp { get; init; } = -1;
    public int Apps { get; init; }
    public int Goals { get; init; }
    public string Rating { get; init; } = "";
    public List<TimeMin> Mins { get; init; } = new();
    public TimeOut? Out { get; init; }
    public string Note { get; init; } = "";
    public string Tone { get; init; } = "info";
}

sealed class TimeMin
{
    public int Day { get; init; }
    public int Min { get; init; }
}

sealed class TimeOut
{
    public int From { get; init; }
    public int To { get; init; }
}

sealed class TimeLane
{
    public string Label { get; init; } = "";
    public List<TimeItem> Items { get; init; } = new();
}

sealed class TimeItem
{
    public int Day { get; init; }
    public string Text { get; init; } = "";
    public string Tone { get; init; } = "info";
    public bool Right { get; init; }
}

sealed class TimeUi
{
    public List<string> Zooms { get; init; } = new();
    public string ZoomSoon { get; init; } = "";
    public string Past { get; init; } = "";
    public string Future { get; init; } = "";
    public string Matches { get; init; } = "Matchs";
    public string Moment { get; init; } = "";
    public string Xi { get; init; } = "";
    public string Decide { get; init; } = "";
    public string Around { get; init; } = "";
    public string NoMatch { get; init; } = "";
    public string NoXi { get; init; } = "";
    public List<string> Cols { get; init; } = new();
    public TimeGo Go { get; init; } = new();
    public string ReadOnly { get; init; } = "";
}

sealed class TimeGo
{
    public string Title { get; init; } = "FM27";
    public string Squad { get; init; } = "Effectif";
    public string Tactics { get; init; } = "Tactiques";
    public string Recruitment { get; init; } = "Recrutement";
    public string Club { get; init; } = "Club";
    public string Back { get; init; } = "‹ Le Temps";
    public string Original { get; init; } = "F9";
    public string Failed { get; init; } = "";
}
