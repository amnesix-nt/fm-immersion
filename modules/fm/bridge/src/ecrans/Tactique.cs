extern alias UnityCore;
using System;
using System.Collections.Generic;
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
    int _facesRev, _errors;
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
        if (!here) { Detach(); DropPill(); _gameView = false; return; }
        if (_gameView) { Detach(); Pill(root, body!, d); return; }
        DropPill();
        var bb = body!.worldBound;
        var rb = root.worldBound;
        var redraw = _layer == null || _layer.panel == null || !ReferenceEquals(_shown, d) || Math.Abs(bb.width - _w) > 1f || Math.Abs(bb.height - _h) > 1f || _facesRev != Faces.Revision;
        if (!redraw) return;
        Detach();
        _w = bb.width; _h = bb.height; _shown = d; _facesRev = Faces.Revision;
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
        const float AX = 18f, AW = 720f, BX = 770f, BW = 700f, CX = 1502f, CW = 2258f - 18f - CX;

        // ---------- à changer dans FM27, puis les preuves ----------
        var y = top;
        L.Add(C(d.Ui.Todo, AX, y, AW, Amber));
        y += 26f;
        if (d.Todo.Count == 0) y += W(L, d.Ui.TodoNone, AX, y, AW, 13.5f, Ink) + 10f;
        var n = 0;
        foreach (var l in d.Todo)
        {
            if (y > H - 250f) break;
            var y0 = y;
            L.Add(T((++n).ToString(), AX, y, 30, 34, 24, Amber, true, TextAnchor.UpperLeft));
            L.Add(C(l.Tag, AX + 38, y, AW - 38, Mute));
            y += 18f;
            y += W(L, l.What, AX + 38, y, AW - 38, 14f, White, true, 2);
            if (l.Why.Length > 0) y += W(L, l.Why, AX + 38, y, AW - 38, 12f, Soft, false, 2);
            y += 9f;
            L.Add(B(AX, y0 - 4, AW, 1, new Color(1f, 1f, 1f, 0.05f)));
        }
        if (d.TodoMore > 0 || n < d.Todo.Count) { L.Add(T(d.Ui.More, AX + 38, y, AW - 38, 20, 12, Amber, true)); y += 26f; }
        y += 8f;
        if (d.Findings.Count > 0 && y < H - 120f)
        {
            L.Add(C(d.Ui.Proofs, AX, y, AW, Amber));
            y += 26f;
            foreach (var f in d.Findings)
            {
                if (y > H - 100f) break;
                L.Add(B(AX, y + 2, 4, 30, Tone(f.Tone)));
                y += W(L, f.Text, AX + 16, y, AW - 16, 12.5f, Ink, false, 3) + 8f;
            }
            y += 6f;
        }
        if (d.Gauges.Count > 0 && y < H - 60f)
        {
            L.Add(C(d.Ui.Gauges, AX, y, AW, Amber));
            y += 24f;
            foreach (var g in d.Gauges)
            {
                if (y > H - 26f) break;
                L.Add(T(g.Label, AX, y, 240, 22, 12.5f, Ink));
                L.Add(B(AX + 246, y + 8, AW - 310, 7, Track));
                L.Add(B(AX + 246, y + 8, (AW - 310) * Math.Clamp(g.Value, 0, 100) / 100f, 7, g.Value >= 70 ? Green : g.Value >= 50 ? Amber : Red));
                L.Add(T(g.Text, AX + AW - 50, y, 50, 22, 15, White, true, TextAnchor.MiddleRight));
                y += 25f;
            }
        }

        // ---------- le onze, poste par poste ----------
        L.Add(B(BX - 26, top - 6, 1, H - top, Rule));
        L.Add(C(d.Ui.Xi, BX, top, BW, Amber));
        var gapsH = 34f + Math.Max(1, d.Gaps.Count) * 30f;
        var py = top + 28f;
        var ph = H - py - gapsH - 22f;
        L.Add(B(BX, py, BW, ph, Grass));
        Recrue.Border(L[L.childCount - 1], Chalk);
        L.Add(B(BX, py + ph / 2f, BW, 1, Chalk));
        L.Add(B(BX + BW / 2f - 60, py + ph / 2f - 60, 120, 120, Clear));
        Recrue.Border(L[L.childCount - 1], Chalk);
        L.Add(B(BX + BW / 2f - 150, py, 300, 70, Clear));
        Recrue.Border(L[L.childCount - 1], Chalk);
        L.Add(B(BX + BW / 2f - 150, py + ph - 70, 300, 70, Clear));
        Recrue.Border(L[L.childCount - 1], Chalk);
        const float Cw = 150f, Fs = 52f;
        // Le onze remplit le terrain : du joueur le plus haut au gardien.
        float yMin = 100f, yMax = 0f;
        foreach (var s in d.Slots) { yMin = Math.Min(yMin, s.Y); yMax = Math.Max(yMax, s.Y); }
        var span = Math.Max(1f, yMax - yMin);
        foreach (var s in d.Slots)
        {
            var cx = BX + 80f + (BW - 160f) * Math.Clamp(s.X, 0, 100) / 100f;
            var cy = py + 44f + (ph - 118f) * (s.Y - yMin) / span;
            var c = Tone(s.Tone);
            L.Add(B(cx - Fs / 2f - 2, cy - Fs / 2f - 2, Fs + 4, Fs + 4, c));
            var face = Face(s.Face, cx - Fs / 2f, cy - Fs / 2f, Fs);
            if (s.Face.Length == 0 || Faces.Get(s.Face) == null)
            {
                // Sans photo dans le pack : ses initiales.
                var wds = s.Name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var ini = wds.Length > 1 ? wds[0][..1] + wds[^1][..1] : s.Name[..Math.Min(2, s.Name.Length)];
                face.Add(Recrue.Txt(ini.ToUpperInvariant(), 0, 0, Fs * S, Fs * S, Math.Max(8, (int)Math.Round(17 * S)), Soft, true, TextAnchor.MiddleCenter));
            }
            L.Add(face);
            if (s.Fit.Length > 0) L.Add(T(s.Fit, cx + Fs / 2f - 6, cy - Fs / 2f - 8, 32, 20, 12.5f, Bg, true, TextAnchor.MiddleCenter, c));
            var cut = s.Name.LastIndexOf(' ');
            L.Add(T((cut > 0 ? s.Name[(cut + 1)..] : s.Name).ToUpperInvariant(), cx - Cw / 2f, cy + Fs / 2f + 3, Cw, 18, 12.5f, White, true, TextAnchor.MiddleCenter));
            // Sous le nom : l'alerte du poste, sinon son rôle avec ballon (le plus court des deux).
            var slash = s.Role.IndexOf(" / ", StringComparison.Ordinal);
            var role = slash > 0 ? s.Role[..slash] : s.Role;
            if (role.Length > 26) role = role[..25] + "…";
            L.Add(T(s.Note.Length > 0 ? s.Note : role, cx - Cw / 2f - 10, cy + Fs / 2f + 20, Cw + 20, 16, 10.5f, s.Note.Length > 0 ? c : Soft, s.Note.Length > 0, TextAnchor.MiddleCenter));
        }
        var gy = py + ph + 12f;
        L.Add(C(d.Ui.Gaps, BX, gy, BW, Amber));
        gy += 24f;
        if (d.Gaps.Count == 0) L.Add(T(d.Ui.GapsNone, BX, gy, BW, 24, 12.5f, Ink));
        foreach (var g in d.Gaps)
        {
            if (gy > H - 24f) break;
            L.Add(T(g.Pos, BX, gy + 2, 66, 22, 12, Bg, true, TextAnchor.MiddleCenter, Tone(g.Tone)));
            L.Add(T(g.Text, BX + 78, gy, BW - 78, 26, 12.5f, Ink));
            gy += 30f;
        }

        // ---------- contre le prochain adversaire ----------
        L.Add(B(CX - 16, top - 6, 1, H - top, Rule));
        var oy = top;
        var o = d.Opp;
        if (o != null)
        {
            L.Add(C(d.Ui.Opp, CX, oy, CW, Amber));
            oy += 24f;
            if (o.Sub.Length > 0) { L.Add(T(o.Sub, CX, oy, CW, 20, 12, Soft)); oy += 28f; }
            if (o.Lines.Count == 0) oy += W(L, d.Ui.OppNone, CX, oy, CW, 13f, Ink) + 10f;
            foreach (var l in o.Lines)
            {
                if (oy > H - 240f) break;
                L.Add(B(CX, oy + 2, 3, 34, Tone(l.Tone)));
                L.Add(C(l.Tag, CX + 14, oy, CW - 14, Mute));
                oy += 18f;
                oy += W(L, l.What, CX + 14, oy, CW - 14, 13.5f, White, true, 3);
                if (l.Why.Length > 0) oy += W(L, l.Why, CX + 14, oy, CW - 14, 12f, Soft, false, 2);
                oy += 10f;
            }
            if (o.Orders.Count > 0 && oy < H - 130f)
            {
                oy += 6f;
                L.Add(C(d.Ui.Orders, CX, oy, CW, Amber));
                oy += 26f;
                foreach (var r in o.Orders)
                {
                    if (oy > H - 96f) break;
                    L.Add(T(r.Name, CX, oy, CW - 190, 20, 13.5f, White, true));
                    L.Add(T(r.Pos, CX + CW - 186, oy, 186, 20, 11, Mute, false, TextAnchor.MiddleRight));
                    oy += 20f;
                    oy += W(L, r.Text, CX, oy, CW, 12f, Soft, false, 2) + 8f;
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
    public TacticUi Ui { get; init; } = new();

    internal void Trim()
    {
        if (Todo.Count > 8) Todo.RemoveRange(8, Todo.Count - 8);
        if (Slots.Count > 11) Slots.RemoveRange(11, Slots.Count - 11);
        if (Findings.Count > 5) Findings.RemoveRange(5, Findings.Count - 5);
        if (Gaps.Count > 5) Gaps.RemoveRange(5, Gaps.Count - 5);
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
}
