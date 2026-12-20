extern alias UnityCore;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// « Ta tactique, jugée sur ce qu'elle produit » (0.22.0) : l'écran Tactiques de FM27 commence par la conclusion de
// l'adjoint sur la tactique réellement jouée (la garder, la corriger, la remettre en cause), puis, de gauche à droite :
// ce qu'il faut changer dans FM27, les preuves (bilan, xG, constats, jauges du jeu), le onze poste par poste avec les
// postes fragiles, et les réglages contre le prochain adversaire.
//
// - Lecture seule : tout est calculé et rédigé par FM Immersion (bloc « tactic » de fmimmersion-aujourdhui.json).
// - « Écran du jeu » rend le planificateur de FM27 (pour régler la tactique) ; une pastille ambre ramène la vue.
public sealed class Tactique
{
    public void Stop() { try { Detach(); DropPill(); } catch { } }

    static readonly Color Bg = new(0.027f, 0.043f, 0.063f, 1f);        // #070B10
    static readonly Color Panel = new(1f, 1f, 1f, 0.028f);
    static readonly Color Rule = new(0.094f, 0.122f, 0.153f, 1f);
    static readonly Color Ink = new(0.847f, 0.871f, 0.902f, 1f);
    static readonly Color White = new(0.95f, 0.957f, 0.969f, 1f);
    static readonly Color Soft = new(0.553f, 0.592f, 0.639f, 1f);
    static readonly Color Mute = new(0.34f, 0.38f, 0.44f, 1f);
    static readonly Color Amber = new(1f, 0.71f, 0.278f, 1f);
    static readonly Color Green = new(0.247f, 0.749f, 0.498f, 1f);
    static readonly Color Red = new(0.878f, 0.322f, 0.322f, 1f);
    static readonly Color Clear = new(0f, 0f, 0f, 0f);
    static readonly Color Track = new(1f, 1f, 1f, 0.06f);
    static readonly Color Grass = new(0.06f, 0.16f, 0.12f, 1f);
    static readonly Color Chalk = new(1f, 1f, 1f, 0.16f);

    VisualElement? _layer, _pill;
    TacticData? _shown;
    int _facesRev, _errors, _sel = -1, _benchSel = -1, _lineRev = -1;
    int[]? _map;
    TacticData? _mapFor;
    float _w, _h, _scanAt, S = 1f;
    bool _gameView, _stopped, _logged;

    public void Frame()
    {
        if (_stopped || Time.unscaledTime < _scanAt) return;
        _scanAt = Time.unscaledTime + 0.25f;
        var t0 = Meter.Start();
        try { Tick(); }
        catch (Exception e) { Detach(); DropPill(); Fail(e); }
        finally { Meter.Stop(t0); }
    }

    void Tick()
    {
        var d = TodayWindow.Current == null ? null : Vues.Data?.Tactic;
        var root = GameUi.Root();
        if (!Skin.On || root == null || d == null || d.Slots.Count == 0) { Detach(); DropPill(); return; }
        var body = GameUi.Child(root, "MenuBody");
        var screen = body != null && body.childCount > 0 ? body[0] : null;
        var match = GameUi.Child(root, "MenuBodyMatch");
        var here = screen != null && (screen.name ?? "").StartsWith("Tactic", StringComparison.Ordinal) && (match == null || match.childCount == 0);
        if (!here) { GameLineup.Away(); Detach(); DropPill(); _gameView = false; return; }
        GameLineup.OnPage();
        if (_gameView) { Detach(); Pill(root, body!, d); return; }
        DropPill();
        var bb = body!.worldBound;
        var rb = root.worldBound;
                var redraw = _layer == null || _layer.panel == null || !ReferenceEquals(_shown, d) || Math.Abs(bb.width - _w) > 1f || Math.Abs(bb.height - _h) > 1f || _facesRev != Faces.Revision || _lineRev != GameLineup.Rev;
        if (!redraw) return;
        Detach();
        _w = bb.width; _h = bb.height; _shown = d; _facesRev = Faces.Revision; _lineRev = GameLineup.Rev;
        var layer = new VisualElement { name = "FMImmersionTactique", pickingMode = PickingMode.Position };
        layer.style.position = Position.Absolute;
        layer.style.left = bb.x - rb.x; layer.style.top = bb.y - rb.y; layer.style.width = bb.width; layer.style.height = bb.height;
        layer.style.backgroundColor = Bg;
        layer.style.overflow = Overflow.Hidden;
        Build(layer, d, bb.width, bb.height);
        root.Insert(Math.Min(root.IndexOf(body) + 1, root.childCount), layer);
        _layer = layer;
        if (!_logged) Plugin.Log.LogInfo($"Tactique : page posée ({d.Todo.Count} réglages, {d.Slots.Count} postes, {bb.width:0}×{bb.height:0}).");
        _logged = true;
    }

    VisualElement B(float x, float y, float w, float h, Color c) => Recrue.Box(x * S, y * S, w * S, h * S, c);

    Label T(string t, float x, float y, float w, float h, float size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, Color? fill = null)
        => Recrue.Txt(t, x * S, y * S, w * S, h * S, Math.Max(8, (int)Math.Round(size * S)), c, bold, align, fill);

    Label C(string t, float x, float y, float w, Color c, TextAnchor align = TextAnchor.MiddleLeft)
    {
        var l = T(t.ToUpperInvariant(), x, y, w, 18, 10.5f, c, true, align);
        l.style.letterSpacing = 1.8f * S;
        return l;
    }

    /// <summary>Texte sur plusieurs lignes ; rend la hauteur prise (estimée d'après la longueur).</summary>
    float W(VisualElement L, string t, float x, float y, float w, float size, Color c, bool bold = false, int maxLines = 3)
    {
        var perLine = Math.Max(8f, w / (size * (bold ? 0.56f : 0.52f)));
        var lines = Math.Clamp((int)Math.Ceiling(t.Length / perLine), 1, maxLines);
        var h = lines * size * 1.32f + 2f;
        var l = T(t, x, y, w, h, size, c, bold, TextAnchor.UpperLeft);
        l.style.whiteSpace = WhiteSpace.Normal;
        L.Add(l);
        return h;
    }

    void Bar(VisualElement L, string label, int value, float x, float y, float w, float labelW)
    {
        L.Add(T(label, x, y, labelW, 21, 12f, Ink));
        L.Add(B(x + labelW + 6, y + 8, w - labelW - 56, 6, Track));
        L.Add(B(x + labelW + 6, y + 8, (w - labelW - 56) * Math.Clamp(value, 0, 100) / 100f, 6, value >= 70 ? Green : value >= 50 ? Amber : Red));
        L.Add(T(value.ToString(), x + w - 44, y, 44, 21, 14, White, true, TextAnchor.MiddleRight));
    }

    VisualElement Face(string path, float x, float y, float size)
    {
        var f = B(x, y, size, size, new Color(0.08f, 0.11f, 0.15f, 1f));
        var tex = path.Length > 0 ? Faces.Get(path) : null;
        if (tex != null)
        {
            f.style.backgroundImage = new StyleBackground(tex);
            f.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
        }
        return f;
    }

    // Vignette d'un joueur : sa photo, sinon ses initiales.
    VisualElement Thumb(string path, string name, float x, float y, float size)
    {
        var face = Face(path, x, y, size);
        if ((path.Length == 0 || Faces.Get(path) == null) && name.Length > 0)
        {
            var wds = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var ini = wds.Length > 1 ? wds[0][..1] + wds[^1][..1] : name[..Math.Min(2, name.Length)];
            face.Add(Recrue.Txt(ini.ToUpperInvariant(), 0, 0, size * S, size * S, Math.Max(8, (int)Math.Round(15 * S)), Soft, true, TextAnchor.MiddleCenter));
        }
        return face;
    }

    static Color Tone(string tone) => tone switch { "good" => Green, "bad" => Red, "warn" => Amber, _ => new Color(0.31f, 0.70f, 0.96f, 1f) };

    void Build(VisualElement L, TacticData d, float w, float h)
    {
        S = w / 2258f;
        var H = h / S;
        var club = Recrue.Tint(Vues.Data?.Recruit?.Tint ?? "");
        var tone = Tone(d.Verdict.Tone);

        // ---------- la décision : la conclusion de l'adjoint, puis les chiffres qui la portent ----------
        const float HeadH = 104f;
        L.Add(Recrue.Img(B(-80, -160, 1200, 420, Bg), Recrue.Glow(), new Color(club.r, club.g, club.b, 0.55f)));
        L.Add(C(d.Ui.Title + "  ·  « " + d.Name + " »  ·  " + d.Form, 18, 8, 900, Amber));
        L.Add(Recrue.Img(B(4, 30, 900, 46, Bg), Recrue.Banner(), tone));
        var hd = T(d.Verdict.Head.ToUpperInvariant(), 20, 30, 860, 46, 25, Bg, true);
        hd.style.letterSpacing = 1f * S;
        L.Add(hd);
        L.Add(T(d.Verdict.Text, 20, 78, 900, 22, 12.5f, Soft));
        var nk = Math.Min(6, d.Kpis.Count);
        const float KX = 940f;
        var kw = nk > 0 ? (2258f - 18f - KX) / nk : 0f;
        for (var i = 0; i < nk; i++)
        {
            var k = d.Kpis[i];
            var x = KX + i * kw;
            L.Add(B(x, 10, kw - 10, HeadH - 18, Panel));
            L.Add(B(x, 10, kw - 10, 3, Tone(k.Tone)));
            L.Add(T(k.Value, x + 12, 20, kw - 34, 44, k.Value.Length > 11 ? 23 : 30, White, true));
            L.Add(C(k.Label, x + 12, 68, kw - 34, Soft));
        }
        L.Add(B(0, HeadH, 2258, 1, Rule));

        var top = HeadH + 14f;
        const float AX = 18f, AW = 548f, BX = 606f, BW = 560f, CX = 1206f, CW = 500f, DX = 1746f, DW = 2258f - 18f - DX;

        // ---------- colonne 1 : à changer dans FM27, constats, postes à surveiller, jauges du jeu ----------
        var y = top;
        L.Add(C(d.Ui.Todo, AX, y, AW, Amber));
        y += 26f;
        if (d.Todo.Count == 0) y += W(L, d.Ui.TodoNone, AX, y, AW, 13.5f, Ink) + 10f;
        var n = 0;
        foreach (var l in d.Todo)
        {
            if (y > H - 330f) break;
            var y0 = y;
            L.Add(T((++n).ToString(), AX, y, 30, 34, 22, Amber, true, TextAnchor.UpperLeft));
            L.Add(C(l.Tag, AX + 34, y, AW - 34, Mute));
            y += 17f;
            y += W(L, l.What, AX + 34, y, AW - 34, 13.5f, White, true, 3);
            if (l.Why.Length > 0) y += W(L, l.Why, AX + 34, y, AW - 34, 11.5f, Soft, false, 2);
            y += 8f;
            L.Add(B(AX, y0 - 4, AW, 1, new Color(1f, 1f, 1f, 0.05f)));
        }
        if (d.TodoMore > 0 || n < d.Todo.Count) { L.Add(T(d.Ui.More, AX + 34, y, AW - 34, 20, 12, Amber, true)); y += 24f; }
        y += 6f;
        if (d.Findings.Count > 0 && y < H - 250f)
        {
            L.Add(C(d.Ui.Proofs, AX, y, AW, Amber));
            y += 24f;
            foreach (var f in d.Findings)
            {
                if (y > H - 230f) break;
                var fh = W(L, f.Text, AX + 14, y, AW - 14, 12f, Ink, false, 3);
                L.Add(B(AX, y + 2, 4, fh - 4, Tone(f.Tone)));
                y += fh + 6f;
            }
            y += 6f;
        }
        if (y < H - 170f)
        {
            L.Add(C(d.Ui.Gaps, AX, y, AW, Amber));
            y += 24f;
            if (d.Gaps.Count == 0) { L.Add(T(d.Ui.GapsNone, AX, y, AW, 22, 12f, Ink)); y += 26f; }
            foreach (var g in d.Gaps)
            {
                if (y > H - 150f) break;
                L.Add(T(g.Pos, AX, y + 2, 60, 20, 11.5f, Bg, true, TextAnchor.MiddleCenter, Tone(g.Tone)));
                L.Add(T(g.Text, AX + 70, y, AW - 70, 24, 12f, Ink));
                y += 26f;
            }
            y += 8f;
        }
        if (d.Gauges.Count > 0 && y < H - 50f)
        {
            L.Add(C(d.Ui.Gauges, AX, y, AW, Amber));
            y += 24f;
            foreach (var g in d.Gauges)
            {
                if (y > H - 24f) break;
                Bar(L, g.Label, g.Value, AX, y, AW, 200f);
                y += 23f;
            }
        }

        // ---------- colonne 2 : le onze sur le terrain, le banc, puis le poste choisi et qui mettre à sa place ----------
        L.Add(B(BX - 20, top - 6, 1, H - top, Rule));
        L.Add(C(d.Ui.Xi, BX, top, BW, Amber));
        var ready = GameLineup.State == GameLineup.Step.Ready || GameLineup.State == GameLineup.Step.Sending;
        // Chaque poste de la page retrouve son index dans la sélection du jeu par le joueur qui l'occupe.
        if (ready && (!ReferenceEquals(_mapFor, d) || _map == null))
        {
            _map = d.Slots.Select(x => GameLineup.Xi.FindIndex(m => m.Id.Length > 0 && m.Id == x.Id)).ToArray();
            _mapFor = d;
        }
        GameLineup.Man? At(int k) => ready && _map != null && k < _map.Length && _map[k] >= 0 && _map[k] < GameLineup.Xi.Count ? GameLineup.Xi[_map[k]] : null;
        (string Name, string Pos, string Grade, string Face) Who(string id)
        {
            var sl = d.Slots.Find(x => x.Id == id);
            if (sl != null) return (sl.Name, sl.Pos, sl.Fit, sl.Face);
            var row = Vues.Data?.Effectif?.Rows.Find(x => x.Id == id);
            return row != null ? (row.Name, row.Pos, row.Grade, row.Face) : ("#" + id, "", "", "");
        }
        static string Last(string name) { var c = name.LastIndexOf(' '); return c > 0 ? name[(c + 1)..] : name; }
        const float DetH = 250f, BenchH = 74f;
        var py = top + 26f;
        var ph = H - py - DetH - BenchH - 22f;
        L.Add(B(BX, py, BW, ph, Grass));
        Recrue.Border(L[L.childCount - 1], Chalk);
        L.Add(B(BX, py + ph / 2f, BW, 1, Chalk));
        L.Add(B(BX + BW / 2f - 130, py, 260, 46, Clear));
        Recrue.Border(L[L.childCount - 1], Chalk);
        L.Add(B(BX + BW / 2f - 130, py + ph - 46, 260, 46, Clear));
        Recrue.Border(L[L.childCount - 1], Chalk);
        const float Cw = 124f, Fs = 44f;
        if (_sel < 0 || _sel >= d.Slots.Count)
        {
            _sel = d.Slots.FindIndex(x => x.Tone == "bad");
            if (_sel < 0) _sel = d.Slots.FindIndex(x => x.Tone == "warn");
            if (_sel < 0) _sel = 0;
        }
        float yMin = 100f, yMax = 0f;
        foreach (var s in d.Slots) { yMin = Math.Min(yMin, s.Y); yMax = Math.Max(yMax, s.Y); }
        var span = Math.Max(1f, yMax - yMin);
        for (var k = 0; k < d.Slots.Count; k++)
        {
            var s = d.Slots[k];
            var g = At(k);
            // Le jeu fait foi : si le titulaire a changé depuis le calcul de l'appli, on montre celui du jeu.
            var moved = g != null && g.Id.Length > 0 && g.Id != s.Id;
            var who = moved ? Who(g!.Id) : (s.Name, s.Pos, s.Fit, s.Face);
            var cx = BX + 70f + (BW - 140f) * Math.Clamp(s.X, 0, 100) / 100f;
            var cy = py + 34f + (ph - 96f) * (s.Y - yMin) / span;
            var c = moved ? Tone("info") : Tone(s.Tone);
            var on = k == _sel && _benchSel < 0;
            if (on) L.Add(B(cx - Cw / 2f, cy - Fs / 2f - 8, Cw, Fs + 50, new Color(1f, 0.71f, 0.278f, 0.16f)));
            var hit = B(cx - Cw / 2f, cy - Fs / 2f - 8, Cw, Fs + 50, Clear);
            hit.pickingMode = PickingMode.Position;
            var at = k;
            hit.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _sel = at; _benchSel = -1; _shown = null; _scanAt = 0f; }));
            L.Add(B(cx - Fs / 2f - 2, cy - Fs / 2f - 2, Fs + 4, Fs + 4, on ? Amber : c));
            L.Add(Thumb(who.Item4, who.Item1, cx - Fs / 2f, cy - Fs / 2f, Fs));
            if (who.Item3.Length > 0) L.Add(T(who.Item3, cx + Fs / 2f - 6, cy - Fs / 2f - 8, 30, 19, 12f, Bg, true, TextAnchor.MiddleCenter, c));
            L.Add(T(Last(who.Item1).ToUpperInvariant(), cx - Cw / 2f, cy + Fs / 2f + 3, Cw, 18, 12f, White, true, TextAnchor.MiddleCenter));
            var role = s.RoleIp.Length > 0 ? s.RoleIp : s.Role;
            if (role.Length > 22) role = role[..21] + "…";
            var note = moved ? "" : s.Note;
            L.Add(T(note.Length > 0 ? note : role, cx - Cw / 2f, cy + Fs / 2f + 20, Cw, 16, 10f, note.Length > 0 ? c : Soft, note.Length > 0, TextAnchor.MiddleCenter));
            L.Add(hit);
        }

        // Le banc du jeu : un clic choisit un remplaçant, pour mettre quelqu'un d'autre à sa place.
        var by0 = py + ph + 8f;
        L.Add(C(d.Ui.Bench, BX, by0, 200, Amber));
        var status = GameLineup.State switch
        {
            GameLineup.Step.Idle => d.Ui.LineLater,
            GameLineup.Step.Loading => d.Ui.LineLater,
            GameLineup.Step.Sending => d.Ui.LineReading,
            GameLineup.Step.Failed => d.Ui.LineFailed,
            _ => GameLineup.Note switch { "sent" => d.Ui.LineSent, "same" => d.Ui.LineSame, "failed" => d.Ui.LineFailed, _ => "" },
        };
        if (status.Length > 0) L.Add(T(status, BX + 150, by0, BW - 150, 18, 11.5f, GameLineup.Note == "sent" ? Green : GameLineup.State == GameLineup.Step.Failed || GameLineup.Note == "failed" || GameLineup.Note == "same" ? Red : Soft, true, TextAnchor.MiddleRight));
        if (ready)
        {
            var bn = Math.Min(10, GameLineup.Bench.Count);
            var bw = BW / 5f;
            if (_benchSel >= bn) _benchSel = -1;
            for (var k = 0; k < bn; k++)
            {
                var m = GameLineup.Bench[k];
                var who = Who(m.Id);
                var x = BX + (k % 5) * bw; var yy = by0 + 22f + (k / 5) * 25f;
                var on = k == _benchSel;
                var chip = T(Last(who.Name), x, yy, bw - 6, 22, 11.5f, on ? Bg : Ink, on, TextAnchor.MiddleCenter, on ? Amber : Panel);
                chip.pickingMode = PickingMode.Position;
                var at = k;
                chip.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _benchSel = _benchSel == at ? -1 : at; _shown = null; _scanAt = 0f; }));
                L.Add(chip);
            }
        }

        // Le poste (ou le remplaçant) choisi, et la liste de ceux qu'on peut mettre à sa place.
        {
            var s = d.Slots[_sel];
            var dy = by0 + BenchH;
            const float LW = 276f;
            L.Add(B(BX, dy, BW, DetH, Panel));
            GameLineup.Man? target;
            if (_benchSel >= 0 && ready)
            {
                target = GameLineup.Bench[_benchSel];
                var who = Who(target.Id);
                L.Add(B(BX, dy, 4, DetH, Amber));
                L.Add(T(d.Ui.TagBench.ToUpperInvariant(), BX + 16, dy + 10, 70, 22, 11.5f, Bg, true, TextAnchor.MiddleCenter, Amber));
                L.Add(T(who.Name.ToUpperInvariant(), BX + 16, dy + 38, LW - 24, 26, 17, White, true));
                L.Add(T(who.Pos, BX + 16, dy + 66, LW - 24, 20, 12f, Soft));
            }
            else
            {
                target = At(_sel);
                var moved = target != null && target.Id.Length > 0 && target.Id != s.Id;
                var who = moved ? Who(target!.Id) : (s.Name, s.Pos, s.Fit, s.Face);
                var c = moved ? Tone("info") : Tone(s.Tone);
                L.Add(B(BX, dy, 4, DetH, c));
                L.Add(T(s.Pos, BX + 16, dy + 10, 70, 22, 12f, Bg, true, TextAnchor.MiddleCenter, c));
                if (who.Item3.Length > 0) L.Add(T(who.Item3, BX + LW - 80, dy + 4, 70, 34, 28, c, true, TextAnchor.MiddleRight));
                L.Add(T(who.Item1.ToUpperInvariant(), BX + 16, dy + 38, LW - 24, 26, 17, White, true));
                var ry = dy + 70f;
                void Row(string label, string value, Color col, int lines = 1)
                {
                    if (value.Length == 0 || ry > dy + DetH - 34f) return;
                    L.Add(C(label.TrimEnd(':', ' '), BX + 16, ry, LW - 24, Mute));
                    ry += 16f;
                    ry += W(L, value, BX + 16, ry, LW - 24, 12f, col, true, lines) + 4f;
                }
                Row(d.Ui.WithBall, s.RoleIp, Ink);
                Row(d.Ui.Without, s.RoleOop, Ink);
                if (!moved)
                {
                    Row(d.Ui.Sub, s.Sub.Length > 0 ? s.Sub : d.Ui.NoSub, s.Sub.Length > 0 ? Ink : Red);
                    if (s.Missing.Count > 0) Row(d.Ui.Missing, string.Join(" · ", s.Missing) + (s.Bar.Length > 0 ? " (" + d.Ui.Level.Replace("{{bar}}", s.Bar) + ")" : ""), Red, 2);
                }
            }
            // À droite : qui mettre à sa place. Pour un poste du onze, les doublures classées par l'appli d'abord.
            var lx = BX + LW + 8f; var lw = BW - LW - 20f;
            L.Add(B(lx - 8, dy + 8, 1, DetH - 16, Rule));
            L.Add(C(d.Ui.Replace, lx, dy + 10, lw, Amber));
            if (!ready || target == null || target.Index < 0)
                W(L, GameLineup.State == GameLineup.Step.Failed ? d.Ui.LineFailed : ready ? d.Ui.LineUnknown : d.Ui.LineLater, lx, dy + 36, lw, 12f, Soft, false, 4);
            else
            {
                var pool = new List<GameLineup.Man>();
                if (_benchSel < 0)
                {
                    foreach (var id in s.Subs.Select(x => x.Id))
                    {
                        var m = GameLineup.Bench.Find(x => x.Id == id) ?? GameLineup.Others.Find(x => x.Id == id);
                        if (m != null && !pool.Contains(m)) pool.Add(m);
                    }
                    foreach (var m in GameLineup.Bench) if (!pool.Contains(m)) pool.Add(m);
                }
                foreach (var m in GameLineup.Others) if (!pool.Contains(m)) pool.Add(m);
                var ly = dy + 34f;
                var busy = GameLineup.State == GameLineup.Step.Sending;
                foreach (var m in pool.Take(8))
                {
                    var who = Who(m.Id);
                    var bench = m.Index >= 11;
                    var row = B(lx, ly, lw, 24, Clear);
                    row.pickingMode = PickingMode.Position;
                    var inc = m; var tgt = target;
                    if (!busy) row.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { GameLineup.Swap(inc, tgt); _scanAt = 0f; }));
                    L.Add(row);
                    L.Add(T((bench ? d.Ui.TagBench : d.Ui.TagOut).ToUpperInvariant(), lx, ly + 3, 46, 18, 9.5f, bench ? Bg : Soft, true, TextAnchor.MiddleCenter, bench ? Amber : Track));
                    L.Add(T(who.Name, lx + 54, ly, lw - 150, 24, 12.5f, busy ? Mute : White, true));
                    L.Add(T(who.Pos, lx + lw - 96, ly, 62, 24, 10.5f, Mute, false, TextAnchor.MiddleRight));
                    if (who.Grade.Length > 0) L.Add(T(who.Grade, lx + lw - 30, ly, 30, 24, 12f, Soft, true, TextAnchor.MiddleRight));
                    L.Add(B(lx, ly + 24, lw, 1, new Color(1f, 1f, 1f, 0.04f)));
                    ly += 26f;
                }
            }
        }

        // ---------- colonne 3 : les preuves en chiffres ----------
        L.Add(B(CX - 20, top - 6, 1, H - top, Rule));
        var my = top;
        if (d.Matches.Count > 0)
        {
            L.Add(C(d.Ui.Matches, CX, my, 220, Amber));
            L.Add(C(d.Ui.Cols.Xg, CX + 286, my, 90, Mute, TextAnchor.MiddleRight));
            L.Add(C(d.Ui.Cols.Shots, CX + 376, my, 62, Mute, TextAnchor.MiddleRight));
            L.Add(C("%", CX + 438, my, 62, Mute, TextAnchor.MiddleRight));
            my += 24f;
            foreach (var m in d.Matches)
            {
                L.Add(T(m.Date, CX, my, 44, 22, 11.5f, Mute));
                L.Add(T(m.Score, CX + 46, my + 1, 40, 20, 12.5f, Bg, true, TextAnchor.MiddleCenter, Tone(m.Tone)));
                L.Add(T(m.Opp, CX + 94, my, 196, 22, 12.5f, m.Own ? White : Soft, m.Own));
                L.Add(T(m.Xg, CX + 286, my, 90, 22, 12f, Ink, false, TextAnchor.MiddleRight));
                L.Add(T(m.Shots, CX + 376, my, 62, 22, 12f, Soft, false, TextAnchor.MiddleRight));
                L.Add(T(m.Poss.Replace(" %", ""), CX + 438, my, 62, 22, 12f, Soft, false, TextAnchor.MiddleRight));
                my += 23f;
            }
            my += 12f;
        }
        if (d.Tactics.Count > 1)
        {
            L.Add(C(d.Ui.Tactics, CX, my, CW, Amber));
            my += 24f;
            foreach (var f in d.Tactics)
            {
                L.Add(B(CX, my + 3, 3, 16, f.Current ? Amber : Clear));
                L.Add(T(f.Name, CX + 12, my, 150, 22, 12.5f, f.Current ? White : Soft, f.Current));
                L.Add(T(f.Matches.ToString(), CX + 162, my, 30, 22, 12f, Soft, false, TextAnchor.MiddleRight));
                L.Add(T(f.Record, CX + 204, my, 150, 22, 12f, Ink));
                L.Add(T(f.Ppm, CX + 352, my, 60, 22, 13f, Tone(f.Tone), true, TextAnchor.MiddleRight));
                L.Add(T(f.Xg, CX + 420, my, 80, 22, 12f, Soft, false, TextAnchor.MiddleRight));
                my += 23f;
            }
            my += 12f;
        }
        if (d.Balance.Count > 0)
        {
            L.Add(C(d.Ui.Balance, CX, my, CW, Amber));
            my += 24f;
            foreach (var b in d.Balance)
            {
                if (my > H - 130f) break;
                L.Add(B(CX, my + 7, 8, 8, Tone(b.Tone)));
                L.Add(T(b.Title, CX + 18, my, 150, 22, 12.5f, White, true));
                L.Add(T(b.Text, CX + 170, my, CW - 170, 22, 11.5f, b.Tone == "good" ? Soft : Ink));
                my += 22f;
                if (b.Tip.Length > 0 && my < H - 130f) { my += W(L, b.Tip, CX + 18, my, CW - 18, 11f, Tone(b.Tone), false, 2) + 3f; }
            }
            my += 12f;
        }
        if (d.Areas.Count > 0 && my < H - 70f)
        {
            L.Add(C(d.Ui.Areas, CX, my, CW, Amber));
            my += 24f;
            foreach (var a in d.Areas)
            {
                if (my > H - 22f) break;
                Bar(L, a.Label, a.Value, CX, my, CW, 190f);
                my += 21f;
            }
        }

        // ---------- colonne 4 : contre le prochain adversaire ----------
        L.Add(B(DX - 20, top - 6, 1, H - top, Rule));
        var oy = top;
        var o = d.Opp;
        if (o != null)
        {
            L.Add(C(d.Ui.Opp, DX, oy, DW, Amber));
            oy += 24f;
            if (o.Sub.Length > 0) { L.Add(T(o.Sub, DX, oy, DW, 20, 11.5f, Soft)); oy += 26f; }
            if (o.Lines.Count == 0) oy += W(L, d.Ui.OppNone, DX, oy, DW, 12.5f, Ink) + 10f;
            foreach (var l in o.Lines)
            {
                if (oy > H - 330f) break;
                var o0 = oy;
                L.Add(C(l.Tag, DX + 14, oy, DW - 14, Mute));
                oy += 17f;
                oy += W(L, l.What, DX + 14, oy, DW - 14, 13f, White, true, 3);
                if (l.Why.Length > 0) oy += W(L, l.Why, DX + 14, oy, DW - 14, 11.5f, Soft, false, 2);
                L.Add(B(DX, o0 + 2, 3, oy - o0 - 4, Tone(l.Tone)));
                oy += 8f;
            }
            if (o.Orders.Count > 0 && oy < H - 150f)
            {
                oy += 4f;
                L.Add(C(d.Ui.Orders, DX, oy, DW, Amber));
                oy += 24f;
                foreach (var r in o.Orders)
                {
                    if (oy > H - 110f) break;
                    L.Add(T(r.Name, DX, oy, DW - 170, 20, 13f, White, true));
                    L.Add(T(r.Pos, DX + DW - 166, oy, 166, 20, 10.5f, Mute, false, TextAnchor.MiddleRight));
                    oy += 19f;
                    oy += W(L, r.Text, DX, oy, DW, 11.5f, Soft, false, 2) + 6f;
                }
            }
            if (o.Reads.Count > 0 && oy < H - 120f)
            {
                oy += 4f;
                L.Add(C(d.Ui.Reads, DX, oy, DW, Amber));
                oy += 24f;
                foreach (var r in o.Reads)
                {
                    if (oy > H - 90f) break;
                    oy += W(L, r, DX, oy, DW, 11.5f, Ink, false, 3) + 5f;
                }
            }
        }

        // Bouton : le planificateur du jeu, pour faire les réglages.
        var gw = 36f + d.Ui.Game.Length * 9f;
        var game = T(d.Ui.Game.ToUpperInvariant(), 2258f - 18f - gw, H - 46f, gw, 34, 12.5f, Bg, true, TextAnchor.MiddleCenter, Amber);
        game.style.letterSpacing = 1.4f * S;
        game.pickingMode = PickingMode.Position;
        game.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _gameView = true; _scanAt = 0f; }));
        L.Add(game);
    }

    void Pill(VisualElement root, VisualElement body, TacticData d)
    {
        if (_pill != null && _pill.panel != null) return;
        DropPill();
        var p = Recrue.Txt(d.Ui.Back.ToUpperInvariant(), 0, 0, 30f + d.Ui.Back.Length * 8.6f, 28, 12, Bg, true, TextAnchor.MiddleCenter, Amber);
        p.name = "FMImmersionTactiqueRetour";
        p.style.left = new StyleLength(StyleKeyword.Auto);
        p.style.top = new StyleLength(StyleKeyword.Auto);
        p.style.right = 18; p.style.bottom = 40;
        p.pickingMode = PickingMode.Position;
        p.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _gameView = false; _scanAt = 0f; }));
        root.Insert(Math.Min(root.IndexOf(body) + 1, root.childCount), p);
        _pill = p;
    }

    void DropPill()
    {
        if (_pill != null) { try { _pill.RemoveFromHierarchy(); } catch { } }
        _pill = null;
    }

    void Detach()
    {
        if (_layer != null) { try { _layer.RemoveFromHierarchy(); } catch { } }
        _layer = null; _shown = null;
    }

    void Fail(Exception e)
    {
        _errors++;
        Plugin.Log.LogWarning($"Tactique : erreur {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10) { _stopped = true; Plugin.Log.LogError("Tactique : trop d'erreurs, vue arrêtée, le jeu reste d'origine."); }
    }
}

sealed class TacticData
{
    public string Name { get; init; } = "";
    public string Form { get; init; } = "";
    public TacticVerdict Verdict { get; init; } = new();
    public List<TacticKpi> Kpis { get; init; } = new();
    public List<TacticLine> Todo { get; init; } = new();
    public int TodoMore { get; init; }
    public List<TacticFinding> Findings { get; init; } = new();
    public List<TacticGauge> Gauges { get; init; } = new();
    public List<TacticSlot> Slots { get; init; } = new();
    public List<TacticGapLine> Gaps { get; init; } = new();
    public TacticOpp? Opp { get; init; }
    public List<TacticMatch> Matches { get; init; } = new();
    public List<TacticForm> Tactics { get; init; } = new();
    public List<TacticBalance> Balance { get; init; } = new();
    public List<TacticArea> Areas { get; init; } = new();
    public TacticUi Ui { get; init; } = new();

    internal void Trim()
    {
        if (Todo.Count > 8) Todo.RemoveRange(8, Todo.Count - 8);
        if (Slots.Count > 11) Slots.RemoveRange(11, Slots.Count - 11);
        if (Findings.Count > 5) Findings.RemoveRange(5, Findings.Count - 5);
        if (Gaps.Count > 5) Gaps.RemoveRange(5, Gaps.Count - 5);
        if (Matches.Count > 7) Matches.RemoveRange(7, Matches.Count - 7);
        if (Tactics.Count > 4) Tactics.RemoveRange(4, Tactics.Count - 4);
        if (Balance.Count > 8) Balance.RemoveRange(8, Balance.Count - 8);
        if (Areas.Count > 8) Areas.RemoveRange(8, Areas.Count - 8);
    }
}

sealed class TacticVerdict
{
    public string Tone { get; init; } = "info";
    public string Head { get; init; } = "";
    public string Text { get; init; } = "";
}

sealed class TacticKpi
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
    public string Tone { get; init; } = "info";
}

sealed class TacticLine
{
    public string Tag { get; init; } = "";
    public string What { get; init; } = "";
    public string Why { get; init; } = "";
    public string Tone { get; init; } = "warn";
}

sealed class TacticFinding
{
    public string Tone { get; init; } = "info";
    public string Text { get; init; } = "";
}

sealed class TacticGauge
{
    public string Label { get; init; } = "";
    public int Value { get; init; }
    public string Text { get; init; } = "";
}

sealed class TacticSlot
{
    public int X { get; init; }
    public int Y { get; init; }
    public string Name { get; init; } = "";
    public string Pos { get; init; } = "";
    public string Role { get; init; } = "";
    public string Fit { get; init; } = "";
    public string Tone { get; init; } = "info";
    public string Note { get; init; } = "";
    public string Face { get; init; } = "";
    public string RoleIp { get; init; } = "";
    public string RoleOop { get; init; } = "";
    public string Sub { get; init; } = "";
    public List<string> Missing { get; init; } = new();
    public string Bar { get; init; } = "";
    public string Id { get; init; } = "";
    public List<TacticSub> Subs { get; init; } = new();
}

sealed class TacticSub
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
}

sealed class TacticGapLine
{
    public string Pos { get; init; } = "";
    public string Text { get; init; } = "";
    public string Tone { get; init; } = "warn";
}

sealed class TacticOpp
{
    public string Name { get; init; } = "";
    public string Sub { get; init; } = "";
    public List<TacticLine> Lines { get; init; } = new();
    public List<TacticOrder> Orders { get; init; } = new();
    public List<string> Reads { get; init; } = new();
}

sealed class TacticOrder
{
    public string Name { get; init; } = "";
    public string Pos { get; init; } = "";
    public string Text { get; init; } = "";
}

sealed class TacticUi
{
    public string Title { get; init; } = "";
    public string Todo { get; init; } = "";
    public string TodoNone { get; init; } = "";
    public string More { get; init; } = "";
    public string Proofs { get; init; } = "";
    public string Gauges { get; init; } = "";
    public string Xi { get; init; } = "";
    public string Gaps { get; init; } = "";
    public string GapsNone { get; init; } = "";
    public string Opp { get; init; } = "";
    public string OppNone { get; init; } = "";
    public string Orders { get; init; } = "";
    public string Game { get; init; } = "";
    public string Back { get; init; } = "";
    public string Adjoint { get; init; } = "";
    public string Matches { get; init; } = "";
    public string Tactics { get; init; } = "";
    public string Balance { get; init; } = "";
    public string Areas { get; init; } = "";
    public string Reads { get; init; } = "";
    public string WithBall { get; init; } = "";
    public string Without { get; init; } = "";
    public string Sub { get; init; } = "";
    public string NoSub { get; init; } = "";
    public string Missing { get; init; } = "";
    public string Level { get; init; } = "";
    public TacticCols Cols { get; init; } = new();
    public string Bench { get; init; } = "Le banc";
    public string Replace { get; init; } = "Mettre à sa place";
    public string TagBench { get; init; } = "Banc";
    public string TagOut { get; init; } = "Hors";
    public string LineReading { get; init; } = "Lecture de ta compo dans le jeu…";
    public string LineSent { get; init; } = "Changement fait dans le jeu.";
    public string LineSame { get; init; } = "Le jeu n'a pas pris ce changement.";
    public string LineLater { get; init; } = "Compo du jeu pas encore lue : passe par un autre écran (Effectif, Portail) puis reviens ici.";
    public string LineFailed { get; init; } = "Compo du jeu illisible pour l'instant.";
    public string LineUnknown { get; init; } = "Ce poste n'est pas retrouvé dans la compo du jeu : passe par « Écran du jeu ».";
}

sealed class TacticCols
{
    public string Opp { get; init; } = "";
    public string Xg { get; init; } = "xG";
    public string Shots { get; init; } = "";
    public string Poss { get; init; } = "";
    public string Ppm { get; init; } = "";
}

sealed class TacticMatch
{
    public string Date { get; init; } = "";
    public string Opp { get; init; } = "";
    public string Score { get; init; } = "";
    public string Tone { get; init; } = "info";
    public string Xg { get; init; } = "";
    public string Shots { get; init; } = "";
    public string Poss { get; init; } = "";
    public bool Own { get; init; }
}

sealed class TacticForm
{
    public string Name { get; init; } = "";
    public int Matches { get; init; }
    public string Record { get; init; } = "";
    public string Ppm { get; init; } = "";
    public string Xg { get; init; } = "";
    public bool Current { get; init; }
    public string Tone { get; init; } = "info";
}

sealed class TacticBalance
{
    public string Tone { get; init; } = "info";
    public string Title { get; init; } = "";
    public string Text { get; init; } = "";
    public string Tip { get; init; } = "";
}

sealed class TacticArea
{
    public string Label { get; init; } = "";
    public int Value { get; init; }
    public string Session { get; init; } = "";
}
