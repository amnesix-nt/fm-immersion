extern alias UnityCore;
using System;
using System.Linq;
using System.Collections.Generic;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// « L'effectif en données » (0.16.0) : l'écran Effectif de FM27 montre tout l'effectif d'un coup, la donnée d'abord.
// Une ligne par joueur : note de projet (rentre-t-il dans la tactique ?), forme, rythme, minutes, buts, note, puis ses
// stats de match colorées par son rang dans sa ligne (vert : meilleur quart, rouge : moins bon quart). À droite, le
// joueur choisi dans le visuel « scène » : ce qui fait sa note, ses points forts et faibles en match.
//
// - Lecture seule : tout est calculé par FM Immersion (bloc « effectif » de fmimmersion-aujourdhui.json).
// - « Écran du jeu » rend l'Effectif de FM27 (pour agir sur un joueur) ; une pastille ambre ramène la vue.
// - La vue en lignes « Le Temps » s'ouvre d'ici, par un bouton. F9 rend le jeu d'origine.
public sealed class Effectif
{
    /// <summary>Retire la vue (rechargement à chaud, arrêt).</summary>
    public void Stop() { try { Ecrans.EffectifCovering = false; Detach(); DropPill(); } catch { } }


    static readonly Color Bg = new(0.027f, 0.043f, 0.063f, 1f);        // #070B10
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

    VisualElement? _layer, _pill;
    EffectifData? _shown;
    int _facesRev, _errors, _sel;
    float _w, _h, _scanAt, S = 1f;
    bool _gameView, _stopped, _logged;

    public void Frame()
    {
        if (_stopped || Time.unscaledTime < _scanAt) return;
        _scanAt = Time.unscaledTime + 0.25f;
        var t0 = Meter.Start();
        try { Tick(); }
        catch (Exception e) { Ecrans.EffectifCovering = false; Detach(); DropPill(); Fail(e); }
        finally { Meter.Stop(t0); }
    }

    void Tick()
    {
        var today = TodayWindow.Current;
        var d = today == null ? null : Vues.Data?.Effectif;
        var root = GameUi.Root();
        if (!Skin.On || root == null || d == null || d.Rows.Count == 0) { Ecrans.EffectifCovering = false; Detach(); DropPill(); return; }
        var body = GameUi.Child(root, "MenuBody");
        var screen = body != null && body.childCount > 0 ? body[0] : null;
        var match = GameUi.Child(root, "MenuBodyMatch");
        var here = screen != null && screen.name == "SquadScreen" && (match == null || match.childCount == 0);
        if (!here) { Ecrans.EffectifCovering = false; Detach(); DropPill(); _gameView = false; return; }
        if (TempsWindow.Open) { Ecrans.EffectifCovering = true; Detach(); DropPill(); return; }
        if (_gameView) { Ecrans.EffectifCovering = false; Detach(); Pill(root, body!, d); return; }
        Ecrans.EffectifCovering = true;
        DropPill();
        var bb = body!.worldBound;
        var rb = root.worldBound;
        var redraw = _layer == null || _layer.panel == null || !ReferenceEquals(_shown, d) || Math.Abs(bb.width - _w) > 1f || Math.Abs(bb.height - _h) > 1f || _facesRev != Faces.Revision;
        if (!redraw) return;
        Detach();
        _w = bb.width; _h = bb.height; _shown = d; _facesRev = Faces.Revision;
        var layer = new VisualElement { name = "FMImmersionEffectif", pickingMode = PickingMode.Position };
        layer.style.position = Position.Absolute;
        layer.style.left = bb.x - rb.x; layer.style.top = bb.y - rb.y; layer.style.width = bb.width; layer.style.height = bb.height;
        layer.style.backgroundColor = Bg;
        layer.style.overflow = Overflow.Hidden;
        Build(layer, d, today!, bb.width, bb.height);
        root.Insert(Math.Min(root.IndexOf(body) + 1, root.childCount), layer);
        _layer = layer;
        if (!_logged) Plugin.Log.LogInfo($"Effectif : table posée ({d.Rows.Count} joueurs, {d.Cols.Count} colonnes, {bb.width:0}×{bb.height:0}).");
        _logged = true;
    }

    VisualElement B(float x, float y, float w, float h, Color c) => Recrue.Box(x * S, y * S, w * S, h * S, c);

    Label T(string t, float x, float y, float w, float h, float size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, Color? fill = null)
        => Recrue.Txt(t, x * S, y * S, w * S, h * S, Math.Max(8, (int)Math.Round(size * S)), c, bold, align, fill);

    Label C(string t, float x, float y, float w, Color c, TextAnchor align = TextAnchor.MiddleLeft)
    {
        var l = T(t.ToUpperInvariant(), x, y, w, 18, 10.5f, c, true, align);
        l.style.letterSpacing = 1.6f * S;
        return l;
    }

    VisualElement Face(string path, float x, float y, float size)
    {
        var f = B(x, y, size, size, Clear);
        var tex = path.Length > 0 ? Faces.Get(path) : null;
        if (tex != null)
        {
            f.style.backgroundImage = new StyleBackground(tex);
            f.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
        }
        return f;
    }

    static Color CellCol(string tone) => tone switch { "good" => Green, "bad" => Red, "warn" => Amber, _ => Ink };

    void Select(int at) { _sel = at; _shown = null; _scanAt = 0f; }

    void Build(VisualElement L, EffectifData d, TodayData today, float w, float h)
    {
        S = w / 2258f;
        var H = h / S;
        if (_sel >= d.Rows.Count) _sel = 0;
        var p = d.Rows[_sel];
        var club = Recrue.Tint(Vues.Data?.Recruit?.Tint ?? "");

        // ---------- la table ----------
        const float TW = 1640f, NameX = 78f, NameW = 226f, PosX = 306f, PosW = 150f, AgeX = 458f, GradeX = 498f, CellX = 552f;
        var nCols = Math.Max(1, d.Cols.Count);
        var cw = (TW - CellX - 8f) / nCols;
        L.Add(C(d.Title, 16, 8, 300, Amber));
        L.Add(T(d.Lead + "  ·  " + d.Ui.Legend, 320, 8, TW - 330, 18, 11, Soft));
        const float HeadY = 32f, Top = 56f;
        L.Add(B(0, HeadY, TW, 24, new Color(1f, 1f, 1f, 0.035f)));
        L.Add(C(d.Ui.Player, NameX, HeadY + 3, NameW, Soft));
        L.Add(C(d.Ui.Grade, GradeX - 8, HeadY + 3, 56, Soft, TextAnchor.MiddleCenter));
        for (var i = 0; i < d.Cols.Count; i++) L.Add(C(d.Cols[i], CellX + i * cw, HeadY + 3, cw - 8, Soft, TextAnchor.MiddleRight));
        var n = d.Rows.Count;
        var rh = Math.Clamp((H - Top - 6f) / n, 17f, 30f);
        var shown = Math.Min(n, (int)((H - Top - 2f) / rh));
        var fs = rh >= 24f ? 13f : rh >= 20f ? 12f : 11f;
        var prevLine = "";
        for (var k = 0; k < shown; k++)
        {
            var r = d.Rows[k];
            var y = Top + k * rh;
            var on = k == _sel;
            var row = B(0, y, TW, rh, on ? new Color(1f, 0.71f, 0.278f, 0.13f) : (k & 1) == 1 ? new Color(1f, 1f, 1f, 0.018f) : Clear);
            row.pickingMode = PickingMode.Position;
            var at = k;
            row.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select(at)));
            L.Add(row);
            // Changement de ligne (gardiens, défense, milieu, attaque) : un trait plus net.
            if (r.Line != prevLine && k > 0) L.Add(B(0, y, TW, 1, new Color(1f, 0.71f, 0.278f, 0.35f)));
            prevLine = r.Line;
            L.Add(B(0, y, 4, rh, on ? Amber : r.Starter ? Recrue.ToneCol(r.Tone) : Clear));
            if (r.Num > 0) L.Add(T(r.Num.ToString(), 8, y, 30, rh, fs, Mute, true, TextAnchor.MiddleRight));
            L.Add(Face(r.Face, 44, y + 1, rh - 2));
            var name = T(r.Name, NameX, y, NameW, rh, fs + 0.5f, r.Note.Length > 0 ? Red : r.Starter ? White : new Color(0.72f, 0.75f, 0.79f, 1f), r.Starter);
            L.Add(name);
            L.Add(T(r.Pos, PosX, y, PosW, rh, fs - 1.5f, Soft));
            if (r.Age > 0) L.Add(T(r.Age.ToString(), AgeX, y, 34, rh, fs - 0.5f, Soft, false, TextAnchor.MiddleRight));
            if (r.Grade.Length > 0) L.Add(T(r.Grade, GradeX, y + 1, 40, rh - 2, fs + 2f, Bg, true, TextAnchor.MiddleCenter, Recrue.ToneCol(r.Tone)));
            for (var i = 0; i < r.Cells.Count && i < nCols; i++)
            {
                var c = r.Cells[i];
                var x = CellX + i * cw;
                if (c.Tone == "good" || c.Tone == "bad") L.Add(B(x + 4, y + 1, cw - 6, rh - 2, c.Tone == "good" ? new Color(0.247f, 0.749f, 0.498f, 0.13f) : new Color(0.878f, 0.322f, 0.322f, 0.15f)));
                L.Add(T(c.T, x, y, cw - 8, rh, fs, c.T == "–" ? Mute : CellCol(c.Tone), c.Tone == "good" || c.Tone == "bad", TextAnchor.MiddleRight));
            }
        }

        // ---------- le joueur choisi, en scène ----------
        const float PX = 1664f; var PW = 2258f - 18f - PX;
        L.Add(B(TW, 0, 1, H, Rule));
        L.Add(Recrue.Img(B(PX - 60, -120, PW + 120, 620, Bg), Recrue.Glow(), club));
        if (p.Grade.Length > 0) L.Add(T(p.Grade, PX + PW - 300, -40, 320, 380, 300, new Color(1f, 1f, 1f, 0.06f), true, TextAnchor.MiddleCenter));
        L.Add(Face(p.Face, PX + 10, 14, 250));
        var cut = p.Name.LastIndexOf(' ');
        var first = cut > 0 ? p.Name[..cut] : "";
        var last = cut > 0 ? p.Name[(cut + 1)..] : p.Name;
        if (first.Length > 0) L.Add(T(first.ToUpperInvariant(), PX, 262, PW, 26, 19, new Color(0.62f, 0.79f, 0.93f, 1f), true));
        L.Add(T(last.ToUpperInvariant(), PX - 3, 284, PW, 70, Math.Min(62f, PW / Math.Max(1, last.Length) / 0.6f), White, true));
        L.Add(T(p.Pos + (p.Age > 0 ? "  ·  " + p.Age : "") + (p.Starter ? "  ·  " + d.Ui.Starter : ""), PX, 352, PW, 20, 12.5f, Soft));
        var py = 380f;
        var tone = Recrue.ToneCol(p.Tone);
        L.Add(Recrue.Img(B(PX - 14, py, PW + 14, 44, Bg), Recrue.Banner(), tone));
        var head = p.Note.Length > 0 ? p.Note : d.Ui.Grade + (p.Grade.Length > 0 ? " " + p.Grade : "");
        var hd = T(head.ToUpperInvariant(), PX + 14, py, PW - 30, 44, 22, Bg, true);
        hd.style.letterSpacing = 1f * S;
        L.Add(hd);
        py += 58f;
        // Ce qui fait la note : les parts du jugement de l'adjoint, en barres sur 100.
        var parts = p.Parts.Split('·').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        if (parts.Count > 0)
        {
            L.Add(C(d.Ui.Adjoint, PX, py, PW, Amber));
            py += 24f;
            foreach (var part in parts)
            {
                var sp = part.LastIndexOf(' ');
                var num = sp > 0 && float.TryParse(part[(sp + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : -1f;
                L.Add(T(num >= 0 ? part[..sp] : part, PX, py, 200, 24, 12, Ink));
                if (num >= 0)
                {
                    L.Add(B(PX + 204, py + 9, PW - 260, 7, Track));
                    L.Add(B(PX + 204, py + 9, (PW - 260) * Math.Clamp(num, 0f, 100f) / 100f, 7, num >= 80f ? Green : num >= 60f ? Amber : Red));
                    L.Add(T(num.ToString("0"), PX + PW - 46, py, 46, 24, 15, White, true, TextAnchor.MiddleRight));
                }
                py += 28f;
            }
            py += 12f;
        }
        void List(string title, List<string> items, Color col)
        {
            if (items.Count == 0 || py > H - 90f) return;
            L.Add(C(title, PX, py, PW, Amber));
            py += 24f;
            foreach (var it in items.Take(3))
            {
                L.Add(B(PX, py + 3, 3, 18, col));
                L.Add(T(it, PX + 14, py, PW - 14, 24, 13, White, true));
                py += 26f;
            }
            py += 10f;
        }
        List(d.Ui.Strong, p.Strong, Green);
        List(d.Ui.Weak, p.Weak, Red);

        // Boutons : l'écran du jeu (pour agir sur un joueur), la vue en lignes.
        var by = H - 50f;
        var gw = 36f + d.Ui.Game.Length * 9f;
        var game = T(d.Ui.Game.ToUpperInvariant(), PX, by, gw, 34, 12.5f, Bg, true, TextAnchor.MiddleCenter, Amber);
        game.style.letterSpacing = 1.4f * S;
        game.pickingMode = PickingMode.Position;
        game.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _gameView = true; _scanAt = 0f; }));
        L.Add(game);
        var time = today.Temps;
        if (TempsWindow.Owns(today) && time != null)
        {
            var label = time.Ui.Go.Back.TrimStart('‹', ' ');
            var tw = 36f + label.Length * 9f;
            var tb = T(label.ToUpperInvariant(), PX + gw + 10, by, tw, 34, 12.5f, Ink, true, TextAnchor.MiddleCenter, new Color(0.027f, 0.043f, 0.063f, 0.7f));
            tb.style.letterSpacing = 1.4f * S;
            Recrue.Border(tb, Mute);
            tb.pickingMode = PickingMode.Position;
            tb.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { TempsWindow.Open = true; _scanAt = 0f; }));
            L.Add(tb);
        }
    }

    void Pill(VisualElement root, VisualElement body, EffectifData d)
    {
        if (_pill != null && _pill.panel != null) return;
        DropPill();
        var p = Recrue.Txt(d.Ui.Back.ToUpperInvariant(), 0, 0, 30f + d.Ui.Back.Length * 8.6f, 28, 12, Bg, true, TextAnchor.MiddleCenter, Amber);
        p.name = "FMImmersionEffectifRetour";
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
        Plugin.Log.LogWarning($"Effectif : erreur {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10) { _stopped = true; Ecrans.EffectifCovering = false; Plugin.Log.LogError("Effectif : trop d'erreurs, vue arrêtée, le jeu reste d'origine."); }
    }
}

sealed class EffectifData
{
    public string Title { get; init; } = "";
    public string Lead { get; init; } = "";
    public List<string> Cols { get; init; } = new();
    public List<EffectifRow> Rows { get; init; } = new();
    public EffectifUi Ui { get; init; } = new();

    internal void Trim()
    {
        if (Cols.Count > 18) Cols.RemoveRange(18, Cols.Count - 18);
        if (Rows.Count > 44) Rows.RemoveRange(44, Rows.Count - 44);
    }
}

sealed class EffectifRow
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Pos { get; init; } = "";
    public string Line { get; init; } = "";
    public int Num { get; init; }
    public int Age { get; init; }
    public bool Starter { get; init; }
    public string Grade { get; init; } = "";
    public string Tone { get; init; } = "info";
    public string Note { get; init; } = "";
    public List<EffectifCell> Cells { get; init; } = new();
    public List<string> Strong { get; init; } = new();
    public List<string> Weak { get; init; } = new();
    public string Parts { get; init; } = "";
    public string Face { get; init; } = "";
}

sealed class EffectifCell
{
    public string T { get; init; } = "";
    public string Tone { get; init; } = "";
}

sealed class EffectifUi
{
    public string Player { get; init; } = "";
    public string Grade { get; init; } = "";
    public string Strong { get; init; } = "";
    public string Weak { get; init; } = "";
    public string Game { get; init; } = "";
    public string Back { get; init; } = "";
    public string Starter { get; init; } = "";
    public string Adjoint { get; init; } = "";
    public string Legend { get; init; } = "";
}
