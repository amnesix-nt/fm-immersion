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
    // Glisser-déposer (20/12/2026) : un joueur du terrain, du banc ou de la liste glissé sur un autre les échange, par la
    // même commande que le clic. Un appui sans déplacement reste un clic (choisir un poste, un remplaçant).
    GameLineup.Man? _drag;
    string _dragName = "";
    Action? _dragClick;
    float _dragX, _dragY;
    bool _dragging;
    VisualElement? _ghost;
    readonly List<(float X, float Y, float W, float H, GameLineup.Man Man)> _drops = new();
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

    // Postes du jeu en français ou en anglais (« M (C) », « D (G), DL (G) », « D/AL/M (DG) », « GB ») : lignes et côtés.
    static List<(string Line, string Sides)> Posts(string pos)
    {
        var res = new List<(string, string)>();
        foreach (var part in pos.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var o = part.IndexOf('(');
            var lines = (o >= 0 ? part[..o] : part).Trim();
            var c = part.IndexOf(')');
            var sides = o >= 0 && c > o ? part[(o + 1)..c].Trim() : "";
            foreach (var l in lines.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) res.Add((l.ToUpperInvariant(), sides.ToUpperInvariant()));
        }
        return res;
    }
    static bool Keeper(string line) => line is "GB" or "GK" or "G";
    static readonly string[][] Rows = { new[] { "D", "DL", "AL", "WB", "DC" }, new[] { "MD", "DM" }, new[] { "M" }, new[] { "MO", "AM" }, new[] { "BT", "ST", "AT" } };
    static int RowOf(string line) => Array.FindIndex(Rows, r => r.Contains(line));

    /// <summary>3 : c'est son poste ; 2 : même ligne ou ligne voisine du même côté ; 1 : joueur de champ ailleurs ; 0 : poste
    /// inconnu ; -1 : gardien dans le champ ou joueur de champ dans le but.</summary>
    static int PosFit(string want, string has)
    {
        var w = Posts(want); var h = Posts(has);
        if (w.Count == 0 || h.Count == 0) return 0;
        var wk = w.Any(x => Keeper(x.Line)); var hk = h.All(x => Keeper(x.Line));
        if (wk != hk) return -1;
        if (wk) return 3;
        var best = 1;
        foreach (var a in w)
            foreach (var b in h)
            {
                var side = a.Sides.Length == 0 || b.Sides.Length == 0 || a.Sides.Any(ch => b.Sides.Contains(ch));
                if (a.Line == b.Line && side) return 3;
                int ra = RowOf(a.Line), rb = RowOf(b.Line);
                if (a.Line == b.Line || (side && ra >= 0 && rb >= 0 && Math.Abs(ra - rb) <= 1)) best = 2;
            }
        return best;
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
        GameLineup.OnPage(_gameView);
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

    /// <summary>Un élément qu'on peut cliquer ou glisser : l'appui arme le glisser, le relâcher sans bouger fait le clic.</summary>
    void Source(VisualElement el, GameLineup.Man? man, string name, Action click)
    {
        el.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(e =>
        {
            _drag = man; _dragName = name; _dragClick = click; _dragging = false;
            _dragX = e.position.x; _dragY = e.position.y;
        }));
    }

    void DragMove(VisualElement layer, float x, float y)
    {
        if (_drag == null || _drag.Person == null || GameLineup.State != GameLineup.Step.Ready) return;
        if (!_dragging)
        {
            if (Math.Abs(x - _dragX) + Math.Abs(y - _dragY) < 10f * S) return;
            _dragging = true;
            _ghost = Recrue.Txt(_dragName.ToUpperInvariant(), 0, 0, 150 * S, 26 * S, Math.Max(8, (int)Math.Round(12 * S)), Bg, true, TextAnchor.MiddleCenter, Amber);
            layer.Add(_ghost);
        }
        if (_ghost == null) return;
        var o = layer.worldBound;
        _ghost.style.left = x - o.x - 75 * S; _ghost.style.top = y - o.y - 34 * S;
    }

    void DragEnd(VisualElement layer, float x, float y)
    {
        var man = _drag; var click = _dragClick; var was = _dragging;
        _drag = null; _dragClick = null; _dragging = false;
        if (_ghost != null) { try { _ghost.RemoveFromHierarchy(); } catch { } _ghost = null; }
        if (!was) { click?.Invoke(); return; }
        if (man == null) return;
        var o = layer.worldBound;
        float lx = x - o.x, ly = y - o.y;
        foreach (var t in _drops)
        {
            if (lx < t.X || lx > t.X + t.W || ly < t.Y || ly > t.Y + t.H) continue;
            if (ReferenceEquals(t.Man, man) || (t.Man.Id.Length > 0 && t.Man.Id == man.Id)) return;
            // Un titulaire lâché sur un remplaçant : c'est le remplaçant qui prend sa place. Sinon, le joueur glissé
            // prend la place de celui sur lequel on le lâche (titulaire, place vide du onze, ou place sur le banc).
            if (man.Index is >= 0 and < 11 && t.Man.Index >= 11) GameLineup.Swap(t.Man, man);
            else GameLineup.Swap(man, t.Man);
            _scanAt = 0f;
            return;
        }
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
        _drag = null; _dragging = false; _ghost = null; _dragClick = null; _drops.Clear();
        L.RegisterCallback<PointerMoveEvent>((EventCallback<PointerMoveEvent>)(e => DragMove(L, e.position.x, e.position.y)));
        L.RegisterCallback<PointerUpEvent>((EventCallback<PointerUpEvent>)(e => DragEnd(L, e.position.x, e.position.y)));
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
        const float AX = 18f, AW = 410f, BX = 468f, BW = 800f, CX = 1308f, CW = 500f, DX = 1848f, DW = 2258f - 18f - DX;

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

        // ---------- colonne 2 : le onze sur un grand terrain ; à droite le banc, le poste choisi et qui mettre à sa place ----------
        L.Add(B(BX - 20, top - 6, 1, H - top, Rule));
        L.Add(C(d.Ui.Xi, BX, top, 300, Amber));
        var ready = GameLineup.State == GameLineup.Step.Ready || GameLineup.State == GameLineup.Step.Sending;
        // Chaque poste de la page retrouve son index dans la sélection du jeu par le joueur qui l'occupe.
        if (ready && (!ReferenceEquals(_mapFor, d) || _map == null))
        {
            _map = d.Slots.Select(x => x.Id.Length == 0 ? -1 : GameLineup.Xi.FindIndex(m => m.Id == x.Id)).ToArray();
            // Postes vides de l'appli : les postes vides du jeu, dans l'ordre.
            var holes = new Queue<int>(Enumerable.Range(0, GameLineup.Xi.Count).Where(i => GameLineup.Xi[i].Id.Length == 0));
            for (var i = 0; i < _map.Length; i++) if (d.Slots[i].Id.Length == 0 && holes.Count > 0) _map[i] = holes.Dequeue();
            _mapFor = d;
        }
        GameLineup.Man? At(int k) => ready && _map != null && k < _map.Length && _map[k] >= 0 && _map[k] < GameLineup.Xi.Count ? GameLineup.Xi[_map[k]] : null;
        (string Name, string Pos, string Grade, string Face) Who(string id)
        {
            var sl = d.Slots.Find(x => x.Id == id);
            if (sl != null) return (sl.Name, sl.Pos, sl.Fit, sl.Face);
            var row = Vues.Data?.Effectif?.Rows.Find(x => x.Id == id);
            if (row != null) return (row.Name, row.Pos, row.Grade, row.Face);
            var man = d.Men.Find(x => x.Id == id);
            if (man != null) return (man.Name, man.Pos, "", "");
            var gn = GameLineup.NameOf(id);
            return (gn.Length > 0 ? gn : "?", "", "", "");
        }
        static string Last(string name) { var c = name.LastIndexOf(' '); return c > 0 ? name[(c + 1)..] : name; }
        static string Short(string name) { var c = name.LastIndexOf(' '); return c > 0 ? name[..1] + ". " + name[(c + 1)..] : name; }
        static Color CondCol(int v) => v < 80 ? Red : v < 90 ? Amber : Green;
        static Color SharpCol(int v) => v < 70 ? Red : v < 85 ? Amber : Green;
        // Forme et rythme d'un joueur, à droite d'une ligne : deux chiffres colorés (rien si l'appli ne les a pas).
        void State(string id, float x, float yy, float hh, float size)
        {
            var man = d.Men.Find(m => m.Id == id);
            if (man == null) return;
            if (man.Cond is int cv) L.Add(T(cv + " %", x, yy, 38, hh, size, CondCol(cv), true, TextAnchor.MiddleRight));
            if (man.Sharp is int sv) L.Add(T(sv + " %", x + 40, yy, 38, hh, size, SharpCol(sv), true, TextAnchor.MiddleRight));
        }
        string Out(string id) => d.Men.Find(m => m.Id == id)?.Out ?? "";

        const float PW = 450f;
        var py = top + 26f;
        var ph = H - py - 14f;
        L.Add(B(BX, py, PW, ph, Grass));
        Recrue.Border(L[L.childCount - 1], Chalk);
        L.Add(B(BX, py + ph / 2f, PW, 1, Chalk));
        L.Add(B(BX + PW / 2f - 110, py, 220, 54, Clear));
        Recrue.Border(L[L.childCount - 1], Chalk);
        L.Add(B(BX + PW / 2f - 110, py + ph - 54, 220, 54, Clear));
        Recrue.Border(L[L.childCount - 1], Chalk);
        L.Add(T((d.Ui.Cond + " · " + d.Ui.Sharp).ToUpperInvariant(), BX + PW - 200, top, 200, 18, 9.5f, Mute, true, TextAnchor.MiddleRight));
        const float Cw = 112f, Fs = 48f;
        if (_sel < 0 || _sel >= d.Slots.Count)
        {
            _sel = d.Slots.FindIndex(x => x.Tone == "bad");
            if (_sel < 0) _sel = d.Slots.FindIndex(x => x.Tone == "warn");
            if (_sel < 0) _sel = 0;
        }
        // Les lignes de la formation (regroupées à 7 points près) sont réparties sur toute la hauteur, et chaque ligne
        // sur toute la largeur : les noms et les remarques ne se touchent plus.
        var levels = new List<float>();
        foreach (var yv in d.Slots.Select(x => x.Y).OrderBy(v => v)) if (levels.Count == 0 || yv - levels[^1] > 7f) levels.Add(yv);
        int LevelOf(float yv) { var best = 0; for (var i = 1; i < levels.Count; i++) if (Math.Abs(levels[i] - yv) < Math.Abs(levels[best] - yv)) best = i; return best; }
        float xMin = 100f, xMax = 0f;
        foreach (var s in d.Slots) { xMin = Math.Min(xMin, s.X); xMax = Math.Max(xMax, s.X); }
        var xSpan = Math.Max(1f, xMax - xMin);
        for (var k = 0; k < d.Slots.Count; k++)
        {
            var s = d.Slots[k];
            var g = At(k);
            // Le jeu fait foi : si le titulaire a changé depuis le calcul de l'appli, on montre celui du jeu.
            var moved = g != null && g.Id.Length > 0 && g.Id != s.Id;
            var who = moved ? Who(g!.Id) : (s.Name, s.Pos, s.Fit, s.Face);
            var pid = moved ? g!.Id : s.Id;
            var cx = BX + 62f + (PW - 124f) * (s.X - xMin) / xSpan;
            var cy = py + 42f + (ph - 142f) * (levels.Count > 1 ? LevelOf(s.Y) / (float)(levels.Count - 1) : 0.5f);
            var c = moved ? Tone("info") : Tone(s.Tone);
            var on = k == _sel && _benchSel < 0;
            if (on) L.Add(B(cx - Cw / 2f, cy - Fs / 2f - 8, Cw, Fs + 66, new Color(1f, 0.71f, 0.278f, 0.16f)));
            var hit = B(cx - Cw / 2f, cy - Fs / 2f - 8, Cw, Fs + 66, Clear);
            hit.pickingMode = PickingMode.Position;
            var at = k;
            Source(hit, g, Last(who.Item1), () => { _sel = at; _benchSel = -1; _shown = null; _scanAt = 0f; });
            if (g != null) _drops.Add(((cx - Cw / 2f) * S, (cy - Fs / 2f - 8) * S, Cw * S, (Fs + 66) * S, g));
            L.Add(B(cx - Fs / 2f - 2, cy - Fs / 2f - 2, Fs + 4, Fs + 4, on ? Amber : c));
            L.Add(Thumb(who.Item4, who.Item1, cx - Fs / 2f, cy - Fs / 2f, Fs));
            if (who.Item3.Length > 0) L.Add(T(who.Item3, cx + Fs / 2f - 6, cy - Fs / 2f - 8, 30, 19, 12f, Bg, true, TextAnchor.MiddleCenter, c));
            L.Add(T(Last(who.Item1).ToUpperInvariant(), cx - Cw / 2f, cy + Fs / 2f + 4, Cw, 18, 12f, Out(pid).Length > 0 ? Red : White, true, TextAnchor.MiddleCenter));
            var role = s.RoleIp.Length > 0 ? s.RoleIp : s.Role;
            if (role.Length > 20) role = role[..19] + "…";
            var note = moved ? "" : s.Note;
            L.Add(T(note.Length > 0 ? note : role, cx - Cw / 2f, cy + Fs / 2f + 21, Cw, 15, 10f, note.Length > 0 ? c : Soft, note.Length > 0, TextAnchor.MiddleCenter));
            State(pid, cx - 40f, cy + Fs / 2f + 36, 15, 10.5f);
            L.Add(hit);
        }

        // À droite du terrain : le banc du jeu (un clic choisit un remplaçant), avec la forme et le rythme de chacun.
        var SX = BX + PW + 18f; var SW = BW - PW - 18f;
        L.Add(C(d.Ui.Bench, SX, top, 120, Amber));
        var status = GameLineup.State switch
        {
            GameLineup.Step.Idle => d.Ui.LineLater,
            GameLineup.Step.Loading => d.Ui.LineLater,
            GameLineup.Step.Sending => d.Ui.LineReading,
            GameLineup.Step.Failed => d.Ui.LineLater,
            _ => GameLineup.Note switch { "sent" => d.Ui.LineSent, "same" => d.Ui.LineSame, "failed" => d.Ui.LineFailed, _ => "" },
        };
        var benchTop = top + 24f;
        const int BenchMax = 12;
        const float RowH = 23f;
        if (ready)
        {
            L.Add(T(d.Ui.Cond.ToUpperInvariant(), SX + SW - 110, top, 38, 18, 9f, Mute, true, TextAnchor.MiddleRight));
            L.Add(T(d.Ui.Sharp.ToUpperInvariant(), SX + SW - 74, top, 42, 18, 9f, Mute, true, TextAnchor.MiddleRight));
            var bn = Math.Min(BenchMax, GameLineup.Bench.Count);
            if (_benchSel >= bn) _benchSel = -1;
            for (var k = 0; k < bn; k++)
            {
                var m = GameLineup.Bench[k];
                var who = Who(m.Id);
                var yy = benchTop + k * RowH;
                var on = k == _benchSel;
                var row = B(SX, yy, SW, RowH - 2, on ? new Color(1f, 0.71f, 0.278f, 0.22f) : Panel);
                row.pickingMode = PickingMode.Position;
                var at = k;
                Source(row, m, Short(who.Name), () => { _benchSel = _benchSel == at ? -1 : at; _shown = null; _scanAt = 0f; });
                _drops.Add((SX * S, yy * S, SW * S, (RowH - 2) * S, m));
                L.Add(row);
                if (on) L.Add(B(SX, yy, 3, RowH - 2, Amber));
                var ko = Out(m.Id);
                L.Add(T(Short(who.Name), SX + 10, yy, 132, RowH - 2, 11.5f, ko.Length > 0 ? Red : on ? White : Ink, on));
                L.Add(T(ko.Length > 0 ? ko : who.Pos, SX + 142, yy, SW - 142 - 114, RowH - 2, 10f, ko.Length > 0 ? Red : Mute, false, TextAnchor.MiddleRight));
                State(m.Id, SX + SW - 110, yy, RowH - 2, 11f);
                if (who.Grade.Length > 0) L.Add(T(who.Grade, SX + SW - 30, yy, 26, RowH - 2, 11.5f, Soft, true, TextAnchor.MiddleRight));
            }
        }
        else W(L, status, SX, benchTop, SW, 12f, Soft, false, 4);

        // Le poste (ou le remplaçant) choisi, et la liste de ceux qu'on peut mettre à sa place.
        const float DetH = 132f;
        if (_sel >= 0 && _sel < d.Slots.Count)
        {
            var s = d.Slots[_sel];
            var dy = benchTop + BenchMax * RowH + 8f;
            L.Add(B(SX, dy, SW, DetH, Panel));
            GameLineup.Man? target;
            string selId;
            if (_benchSel >= 0 && ready)
            {
                target = GameLineup.Bench[_benchSel];
                var who = Who(target.Id);
                selId = target.Id;
                L.Add(B(SX, dy, 4, DetH, Amber));
                L.Add(T(d.Ui.TagBench.ToUpperInvariant(), SX + 14, dy + 8, 60, 20, 11f, Bg, true, TextAnchor.MiddleCenter, Amber));
                L.Add(T(who.Name.ToUpperInvariant(), SX + 14, dy + 32, SW - 24, 24, 16, White, true));
                L.Add(T(who.Pos, SX + 14, dy + 58, SW - 24, 18, 11.5f, Soft));
            }
            else
            {
                target = At(_sel);
                var moved = target != null && target.Id.Length > 0 && target.Id != s.Id;
                var who = moved ? Who(target!.Id) : (s.Name, s.Pos, s.Fit, s.Face);
                selId = moved ? target!.Id : s.Id;
                var c = moved ? Tone("info") : Tone(s.Tone);
                L.Add(B(SX, dy, 4, DetH, c));
                L.Add(T(s.Pos, SX + 14, dy + 8, 60, 20, 11.5f, Bg, true, TextAnchor.MiddleCenter, c));
                if (who.Item3.Length > 0) L.Add(T(who.Item3, SX + SW - 70, dy + 4, 60, 28, 24, c, true, TextAnchor.MiddleRight));
                L.Add(T(who.Item1.ToUpperInvariant(), SX + 14, dy + 32, SW - 24, 24, 16, White, true));
                var roles = s.RoleIp == s.RoleOop || s.RoleOop.Length == 0 ? s.RoleIp : s.RoleIp + " · " + d.Ui.Without.TrimEnd(':', ' ').ToLowerInvariant() + " : " + s.RoleOop;
                L.Add(T(roles, SX + 14, dy + 56, SW - 24, 17, 11f, Soft));
                if (!moved)
                {
                    var subLine = d.Ui.Sub.TrimEnd(':', ' ') + " : " + (s.Sub.Length > 0 ? s.Sub : d.Ui.NoSub);
                    L.Add(T(subLine, SX + 14, dy + 74, SW - 24, 17, 11f, s.Sub.Length > 0 ? Ink : Red, true));
                    if (s.Missing.Count > 0) W(L, d.Ui.Missing.TrimEnd(':', ' ') + " : " + string.Join(" · ", s.Missing) + (s.Bar.Length > 0 ? " (" + d.Ui.Level.Replace("{{bar}}", s.Bar) + ")" : ""), SX + 14, dy + 92, SW - 24, 10.5f, Red, false, 2);
                }
            }
            var selMan = d.Men.Find(m => m.Id == selId);
            if (selMan != null)
            {
                var parts = new List<string>();
                if (selMan.Cond is int cv) parts.Add(d.Ui.Cond + " " + cv + " %");
                if (selMan.Sharp is int sv) parts.Add(d.Ui.Sharp + " " + sv + " %");
                // Fatigue du jeu, en mots. Seuils tirés des essais du joueur (fiches du 12/12/2026) : sans effet jusqu'à
                // 400, elle coûte à partir de 500 environ ; en dessous de zéro, le joueur est reposé.
                var tired = GameLineup.FatigueOf(selId);
                if (tired is int tv && (tv < 0 || tv >= 400)) parts.Add(tv >= 500 ? d.Ui.TiredHigh : tv >= 400 ? d.Ui.TiredMid : d.Ui.TiredLow);
                if (selMan.Risk.Length > 0) parts.Add(d.Ui.Risk);
                if (selMan.Out.Length > 0) parts.Add(selMan.Out);
                var bad = selMan.Out.Length > 0 || selMan.Risk == "bad" || tired is >= 500 || (selMan.Cond is int c1 && c1 < 80) || (selMan.Sharp is int s1 && s1 < 70);
                var mid = selMan.Risk == "warn" || tired is >= 400 || (selMan.Cond is int c2 && c2 < 90) || (selMan.Sharp is int s2 && s2 < 85);
                if (parts.Count > 0) L.Add(T(string.Join(" · ", parts), SX + 14, dy + DetH - 20, SW - 24, 17, 11f, bad ? Red : mid ? Amber : Green, true));
            }

            // En dessous : qui mettre à sa place, ceux dont c'est le poste d'abord.
            var lx = SX; var lw = SW;
            var ly0 = dy + DetH + 10f;
            L.Add(C(d.Ui.Replace, lx, ly0, 190, Amber));
            if (status.Length == 0 && ready) L.Add(T(d.Ui.Drag, lx + 150, ly0, lw - 150, 18, 10f, Mute, false, TextAnchor.MiddleRight));
            if (status.Length > 0 && ready) L.Add(T(status, lx + 150, ly0, lw - 150, 18, 10.5f, GameLineup.Note == "sent" ? Green : GameLineup.Note == "failed" || GameLineup.Note == "same" ? Red : Soft, true, TextAnchor.MiddleRight));
            if (!ready || target == null || target.Index < 0)
                W(L, ready ? d.Ui.LineUnknown : d.Ui.LineLater, lx, ly0 + 24, lw, 12f, Soft, false, 4);
            else
            {
                var pool = new List<GameLineup.Man>();
                if (_benchSel < 0) foreach (var m in GameLineup.Bench) pool.Add(m);
                foreach (var m in GameLineup.Others) if (!pool.Contains(m)) pool.Add(m);
                // Qui peut jouer là : d'abord ceux dont c'est le poste, puis la même ligne, puis les autres ; jamais un
                // gardien dans le champ ni un joueur de champ dans le but tant qu'il reste quelqu'un d'autre ; les
                // blessés et suspendus en dernier.
                var wantPos = _benchSel < 0 ? s.Pos : Who(target.Id).Pos;
                var first = _benchSel < 0 ? s.Subs.Select(x => x.Id).ToList() : new List<string>();
                var ranked = pool.Select((m, k) => (m, k, fit: PosFit(wantPos, Who(m.Id).Pos), gone: Out(m.Id).Length > 0))
                    .OrderBy(x => x.gone).ThenByDescending(x => x.fit).ThenBy(x => first.IndexOf(x.m.Id) is var f && f >= 0 ? f : 99).ThenBy(x => x.k).ToList();
                if (ranked.Any(x => x.fit >= 0)) ranked = ranked.Where(x => x.fit >= 0).ToList();
                var ly = ly0 + 22f;
                var busy = GameLineup.State == GameLineup.Step.Sending;
                var rows = Math.Max(3, (int)((H - 8f - ly) / 25f));
                foreach (var x in ranked.Take(rows))
                {
                    var m = x.m;
                    var who = Who(m.Id);
                    var bench = m.Index >= 11;
                    var row = B(lx, ly, lw, 23, Clear);
                    row.pickingMode = PickingMode.Position;
                    var inc = m; var tgt = target;
                    if (!busy) Source(row, inc, Short(who.Name), () => { GameLineup.Swap(inc, tgt); _scanAt = 0f; });
                    L.Add(row);
                    L.Add(T((bench ? d.Ui.TagBench : d.Ui.TagOut).ToUpperInvariant(), lx, ly + 3, 40, 17, 9f, bench ? Bg : Soft, true, TextAnchor.MiddleCenter, bench ? Amber : Track));
                    var ko = Out(m.Id);
                    L.Add(T(Short(who.Name), lx + 46, ly, 118, 23, 11.5f, busy ? Mute : x.gone ? Red : x.fit >= 2 ? White : Soft, true));
                    L.Add(T(ko.Length > 0 ? ko : who.Pos, lx + 164, ly, lw - 164 - 114, 23, 10f, ko.Length > 0 ? Red : x.fit >= 3 ? Green : Mute, false, TextAnchor.MiddleRight));
                    State(m.Id, lx + lw - 110, ly, 23, 11f);
                    if (who.Grade.Length > 0) L.Add(T(who.Grade, lx + lw - 30, ly, 26, 23, 11.5f, Soft, true, TextAnchor.MiddleRight));
                    L.Add(B(lx, ly + 24, lw, 1, new Color(1f, 1f, 1f, 0.04f)));
                    ly += 25f;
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
    public List<TacticMan> Men { get; init; } = new();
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

sealed class TacticMan
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Pos { get; init; } = "";
    public int? Cond { get; init; }
    public int? Sharp { get; init; }
    public string Risk { get; init; } = "";
    public string Out { get; init; } = "";
}

sealed class TacticUi
{
    public string Cond { get; init; } = "Forme";
    public string Sharp { get; init; } = "Rythme";
    public string Risk { get; init; } = "Risque de blessure";
    public string TiredLow { get; init; } = "Reposé";
    public string TiredMid { get; init; } = "Fatigue qui monte";
    public string TiredHigh { get; init; } = "Très fatigué";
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
    public string Drag { get; init; } = "Glisse un joueur sur un autre pour les échanger";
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
