extern alias UnityCore;
using System;
using System.Linq;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// « Rentre-t-il chez nous ? » (0.14.0) : l'écran Recrutement de FM27 devient une aide à la décision, comme dans
// l'appli. Chaque joueur suivi y est jugé : ce qu'il apporte au onze du projet (titulaire, doublure, rien), sa note de
// projet (fait pour notre jeu ?), ce qu'il respecte de l'identité du club voulue par la direction, son prix face au
// budget.
//
// - Lecture seule : tout est calculé et rédigé par FM Immersion (bloc « recruit » de fmimmersion-aujourdhui.json).
// - La vue prend la place de l'écran Recrutement du jeu, sous ses barres. « Écran du jeu » la retire pour chercher
//   ou faire une offre ; une pastille ambre la ramène. Elle n'est posée que si le bloc existe.
// - F9 la retire (jeu d'origine). Erreur : la vue est retirée et le jeu reste tel quel.
public sealed class Recrue
{
    /// <summary>Retire la vue (rechargement à chaud, arrêt).</summary>
    public void Stop() { try { Detach(); DropPill(); } catch { } }

    static readonly Color Bg = new(0.043f, 0.059f, 0.078f, 1f);        // #0B0F14
    static readonly Color BgAlt = new(0.059f, 0.078f, 0.102f, 1f);     // #0F141A
    static readonly Color Head = new(0.063f, 0.086f, 0.114f, 1f);      // #10161D
    static readonly Color Rule = new(0.094f, 0.122f, 0.153f, 1f);      // #181F27
    static readonly Color Ink = new(0.847f, 0.871f, 0.902f, 1f);       // #D8DEE6
    static readonly Color White = new(0.95f, 0.957f, 0.969f, 1f);      // #F2F4F7
    static readonly Color Soft = new(0.553f, 0.592f, 0.639f, 1f);      // #8D97A3
    static readonly Color Dim = new(0.37f, 0.415f, 0.467f, 1f);        // #5F6A77
    static readonly Color Amber = new(1f, 0.71f, 0.278f, 1f);          // #FFB547
    static readonly Color Green = new(0.247f, 0.749f, 0.498f, 1f);     // #3FBF7F
    static readonly Color Red = new(0.878f, 0.322f, 0.322f, 1f);       // #E05252
    static readonly Color Blue = new(0.294f, 0.471f, 0.761f, 1f);      // #4B78C2

    
    VisualElement? _layer, _pill;
    RecruitData? _shown;
    int _facesRev;
    float _w, _h, _scanAt;
    bool _gameView, _stopped, _logged;
    int _errors;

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
        var d = TodayWindow.Current == null ? null : Vues.Data?.Recruit;
        var root = GameUi.Root();
        if (!Skin.On || root == null || d == null || d.Players.Count == 0) { Detach(); DropPill(); return; }
        var body = GameUi.Child(root, "MenuBody");
        var screen = body != null && body.childCount > 0 ? body[0] : null;
        var match = GameUi.Child(root, "MenuBodyMatch");
        var here = screen != null && (screen.name ?? "").StartsWith("Recruit", StringComparison.Ordinal) && (match == null || match.childCount == 0);
        if (!here) { Detach(); DropPill(); _gameView = false; return; }
        if (_gameView) { Detach(); Pill(root, body!, d); return; }
        DropPill();
        var bb = body!.worldBound;
        var rb = root.worldBound;
        var redraw = _layer == null || _layer.panel == null || !ReferenceEquals(_shown, d) || Math.Abs(bb.width - _w) > 1f || Math.Abs(bb.height - _h) > 1f || _facesRev != Faces.Revision;
        if (!redraw) return;
        if (Affiche.FontSource == null || Affiche.FontSource.panel == null)
        {
            var title = GameUi.Child(root, "MenuTitle");
            var buttons = title == null ? null : GameUi.Find(title, "ManagingClubButtons", 0);
            var sample = buttons == null ? null : GameUi.Find(buttons, "text", 0);
            if (sample != null) Affiche.FontSource = sample;
        }
        Detach();
        _w = bb.width; _h = bb.height; _shown = d; _facesRev = Faces.Revision;
        var layer = new VisualElement { name = "FMImmersionRecrue", pickingMode = PickingMode.Position };
        layer.style.position = Position.Absolute;
        layer.style.left = bb.x - rb.x; layer.style.top = bb.y - rb.y; layer.style.width = bb.width; layer.style.height = bb.height;
        layer.style.backgroundColor = Bg;
        layer.style.overflow = Overflow.Hidden;
        Build(layer, d, bb.width, bb.height);
        root.Insert(Math.Min(root.IndexOf(body) + 1, root.childCount), layer);
        _layer = layer;
        if (!_logged) Plugin.Log.LogInfo($"Recrutement : « {d.Title} » posé ({d.Players.Count} joueurs, {d.Culture.Count} lignes d'identité).");
        _logged = true;
    }

    // ---------- la scène ----------
    // Tout est placé sur une planche de 2258 de large (la taille du relevé), puis mis à l'échelle de l'écran (S).

    float S = 1f;
    int _sel;

    static Texture2D? _glow, _banner, _pitch;

    static Texture2D Make(int w, int h, Func<float, float, Color> f)
    {
        var t = new Texture2D(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                t.SetPixel(x, h - 1 - y, f((x + 0.5f) / w, (y + 0.5f) / h));   // v = 0 en haut
        t.wrapMode = TextureWrapMode.Clamp;
        t.Apply();
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }

    static float C01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    // Halo rond (blanc, teinté à la couleur du club), bannière en biais, terrain vu en perspective.
    internal static Texture2D Glow() => _glow ??= Make(128, 128, (u, v) =>
    {
        var d = MathF.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2f;
        var a = C01(1f - d);
        return new Color(1f, 1f, 1f, a * a * 0.62f);
    });

    internal static Texture2D Banner() => _banner ??= Make(256, 32, (u, v) =>
    {
        var left = 0.03f * (1f - v);                    // bord gauche en biais
        var a = u < left ? 0f : u < 0.62f ? 1f : C01(1f - (u - 0.62f) / 0.38f);
        return new Color(1f, 1f, 1f, a);
    });

    const float PitchTop = 0.66f;
    static float PitchX(float u, float v) => 0.5f + (u - 0.5f) * (PitchTop + (1f - PitchTop) * v);

    static Texture2D Pitch() => _pitch ??= Make(384, 224, (x, v) =>
    {
        var width = PitchTop + (1f - PitchTop) * v;
        var u = (x - 0.5f) / width + 0.5f;
        if (u < 0f || u > 1f) return new Color(0f, 0f, 0f, 0f);
        var line = 0.006f / width;
        var edge = u < line || u > 1f - line || v < 0.012f || v > 0.988f || MathF.Abs(v - 0.5f) < 0.006f;
        var cx = (u - 0.5f) * 1.5f; var cy = v - 0.5f;
        var circle = MathF.Abs(MathF.Sqrt(cx * cx + cy * cy) - 0.13f) < 0.006f;
        var box = (v > 0.84f || v < 0.16f) && MathF.Abs(MathF.Abs(u - 0.5f) - 0.22f) < line || (MathF.Abs(v - 0.84f) < 0.006f || MathF.Abs(v - 0.16f) < 0.006f) && MathF.Abs(u - 0.5f) < 0.22f;
        if (edge || circle || box) return new Color(1f, 1f, 1f, 0.42f);
        var stripe = ((int)(v * 8f) & 1) == 0;
        var shade = 0.75f + 0.25f * v;                  // plus sombre au fond
        return stripe ? new Color(0.055f * shade, 0.165f * shade, 0.118f * shade, 1f) : new Color(0.063f * shade, 0.188f * shade, 0.129f * shade, 1f);
    });

    internal static Color Tint(string hex)
    {
        if (hex.Length == 7 && hex[0] == '#' && int.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var n))
        {
            var c = new Color(((n >> 16) & 255) / 255f, ((n >> 8) & 255) / 255f, (n & 255) / 255f, 1f);
            // Un peu plus lumineux : un club sombre doit quand même éclairer la scène.
            return new Color(c.r * 0.75f + 0.25f * 0.35f, c.g * 0.75f + 0.25f * 0.6f, c.b * 0.75f + 0.25f, 1f);
        }
        return new Color(0f, 0.43f, 0.75f, 1f);
    }

    internal static Color ToneCol(string tone) => tone switch { "good" => Green, "warn" => Amber, "bad" => Red, _ => Sky };
    static readonly Color Sky = new(0.31f, 0.70f, 0.96f, 1f);          // #4FB3F5
    static readonly Color Track = new(1f, 1f, 1f, 0.06f);
    static readonly Color Mute = new(0.34f, 0.38f, 0.44f, 1f);

    VisualElement B(float x, float y, float w, float h, Color c) => Box(x * S, y * S, w * S, h * S, c);

    Label T(string t, float x, float y, float w, float h, float size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, Color? fill = null)
        => Txt(t, x * S, y * S, w * S, h * S, Math.Max(8, (int)Math.Round(size * S)), c, bold, align, fill);

    Label C(string t, float x, float y, float w, Color c)
    {
        var l = T(t.ToUpperInvariant(), x, y, w, 18, 11, c, true);
        l.style.letterSpacing = 2.2f * S;
        return l;
    }

    internal static VisualElement Img(VisualElement e, Texture2D? tex, Color? tint = null)
    {
        if (tex == null) return e;
        e.style.backgroundColor = new Color(0f, 0f, 0f, 0f);
        e.style.backgroundImage = new StyleBackground(tex);
        if (tint.HasValue) e.style.unityBackgroundImageTintColor = tint.Value;
        return e;
    }

    VisualElement Face(string path, float x, float y, float size, Color back)
    {
        var f = B(x, y, size, size, back);
        var tex = Faces.Get(path);
        if (tex != null)
        {
            f.style.backgroundImage = new StyleBackground(tex);
            f.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
        }
        return f;
    }

    void Build(VisualElement L, RecruitData d, float w, float h)
    {
        S = w / 2258f;
        var H = h / S;
        if (_sel >= d.Players.Count) _sel = 0;
        var p = d.Players[_sel];
        var tone = ToneCol(p.Tone);
        var club = Tint(d.Tint);

        // Le fond : halo aux couleurs du club derrière le joueur, lettre de la note en très grand.
        L.Add(Img(B(300, -160, 720, 560, Bg), Glow(), club));
        if (p.Grade.Length > 0)
        {
            var big = T(p.Grade, 980, -60, 240, 300, 240, new Color(1f, 1f, 1f, 0.05f), true, TextAnchor.MiddleCenter);
            L.Add(big);
        }

        // À gauche : la liste.
        const float RailW = 370f, CardH = 74f;
        L.Add(B(0, 0, RailW, H, new Color(0.02f, 0.031f, 0.047f, 0.93f)));
        L.Add(B(RailW, 0, 1, H, Rule));
        L.Add(C(d.Ui.List, 16, 12, 200, Amber));
        var max = Math.Max(1, (int)((H - 40f) / CardH));
        for (var k = 0; k < d.Players.Count && k < max; k++)
        {
            var q = d.Players[k];
            var y = 40f + k * CardH;
            var on = k == _sel;
            var card = B(0, y, RailW, CardH, on ? new Color(1f, 0.71f, 0.278f, 0.14f) : new Color(0f, 0f, 0f, 0f));
            card.pickingMode = PickingMode.Position;
            var at = k;
            card.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select(at)));
            L.Add(card);
            L.Add(B(0, y, RailW, 1, new Color(1f, 1f, 1f, 0.05f)));
            if (on) L.Add(B(0, y, 3, CardH, Amber));
            var qt = ToneCol(q.Tone);
            L.Add(Face(q.Face, 16, y + 10, 54, Head));
            L.Add(T(q.Name, 82, y + 9, 226, 20, 13.5f, White, true));
            L.Add(T(q.Sub + (q.Pos.Length > 0 ? " · " + q.Pos : ""), 82, y + 29, 226, 16, 11, Soft));
            var v = T(q.Verdict.ToUpperInvariant(), 82, y + 48, 150, 16, 10.5f, qt, true);
            v.style.letterSpacing = 1.4f * S;
            L.Add(v);
            for (var i = 0; i < q.Identity.Count && i < 6; i++)
            {
                var ok = q.Identity[i].Ok;
                var dot = B(236 + i * 12, y + 52, 8, 8, ok == true ? Green : ok == false ? Red : new Color(0f, 0f, 0f, 0f));
                if (ok == null) Border(dot, Mute);
                L.Add(dot);
            }
            if (q.Grade.Length > 0) L.Add(T(q.Grade, 318, y + 14, 40, 46, 32, qt, true, TextAnchor.MiddleCenter));
        }

        // Au centre : le joueur en vignette, puis la donnée (0.17.0 : la grande tête ne disait rien).
        var tag = T((d.Title + (p.Grade.Length > 0 ? "  ·  " + d.Ui.Grade.Replace("{0}", p.Grade) : "")).ToUpperInvariant(), 400, 14, 780, 18, 11, new Color(0.5f, 0.71f, 0.9f, 1f), true);
        tag.style.letterSpacing = 3f * S;
        L.Add(tag);
        L.Add(Face(p.Face, 400, 40, 132, new Color(1f, 1f, 1f, 0.03f)));
        var cut = p.Name.LastIndexOf(' ');
        var first = cut > 0 ? p.Name[..cut] : "";
        var last = cut > 0 ? p.Name[(cut + 1)..] : p.Name;
        if (first.Length > 0) L.Add(T(first.ToUpperInvariant(), 548, 38, 640, 26, 19, new Color(0.62f, 0.79f, 0.93f, 1f), true));
        var size = Math.Min(60f, 640f / Math.Max(1, last.Length) / 0.62f);
        L.Add(T(last.ToUpperInvariant(), 545, 60, 650, 70, size, White, true));
        var cx = 548f;
        foreach (var chip in p.Chips)
        {
            var cw = 20f + chip.Length * 6.5f;
            if (cx + cw > 1196f) break;
            var c = T(chip, cx, 138, cw, 24, 11.5f, Ink, false, TextAnchor.MiddleCenter, new Color(0.027f, 0.043f, 0.063f, 0.7f));
            Border(c, new Color(0.165f, 0.212f, 0.267f, 1f));
            L.Add(c);
            cx += cw + 6f;
        }
        // Le verdict : une bannière en biais à la couleur du verdict, la phrase de l'adjoint dessous.
        L.Add(Img(B(386, 184, 810, 46, Bg), Banner(), tone));
        var head = p.Verdict + (p.Pos.Length > 0 ? " · " + p.Pos : "");
        var vd = T(head.ToUpperInvariant(), 418, 184, 560, 46, 25, Bg, true);
        vd.style.letterSpacing = 1f * S;
        L.Add(vd);
        var say = T("« " + p.Line + " »", 400, 238, 790, 24, 14, new Color(0.9f, 0.92f, 0.94f, 1f));
        say.style.unityFontStyleAndWeight = FontStyle.Italic;
        L.Add(say);

        // Tous ses attributs par famille, face au joueur du duel : vert s'il est meilleur, rouge s'il est moins bon.
        // Sous la dernière famille, la fiabilité : ce qu'on sait, et ce qu'on ne sait pas.
        const float GY = 276f;
        var by = H - 50f;
        var groups = p.Attrs.Take(3).ToList();
        var slots = Math.Max(15, groups.Count == 0 ? 15 : groups.Max(g => g.Rows.Count) + 1);
        var gh = Math.Clamp((by - 10f - GY) / slots, 19f, 34f);
        var gfs = gh >= 28f ? 14f : gh >= 23f ? 13f : 12f;
        const float GW = 256f;
        var lastX = 400f; var lastY = GY;
        for (var gi = 0; gi < groups.Count; gi++)
        {
            var g = groups[gi];
            var gx = 400f + gi * (GW + 16f);
            L.Add(C(g.Group, gx, GY + (gh - 18f) / 2f, GW, Amber));
            L.Add(B(gx, GY + gh - 1, GW, 1, new Color(1f, 0.71f, 0.278f, 0.35f)));
            var gy = GY + gh;
            foreach (var r in g.Rows)
            {
                if (gy + gh > by - 4f) break;
                var better = r.B.HasValue && r.A > r.B.Value; var worse = r.B.HasValue && r.A < r.B.Value;
                L.Add(B(gx, gy + gh - 1, GW, 1, new Color(1f, 1f, 1f, 0.045f)));
                if (r.Key) L.Add(B(gx, gy + gh / 2f - 3f, 6, 6, Amber));
                L.Add(T(r.Label, gx + 12, gy, GW - 100, gh, gfs - 1f, r.Key ? White : Soft, r.Key));
                if (better || worse) L.Add(B(gx + GW - 84, gy + 2, 40, gh - 4, better ? new Color(0.247f, 0.749f, 0.498f, 0.16f) : new Color(0.878f, 0.322f, 0.322f, 0.18f)));
                L.Add(T(r.A.ToString(), gx + GW - 84, gy, 40, gh, gfs + 2f, better ? Green : worse ? Red : White, true, TextAnchor.MiddleCenter));
                if (r.B.HasValue) L.Add(T(r.B.Value.ToString(), gx + GW - 38, gy, 34, gh, gfs - 1f, Mute, false, TextAnchor.MiddleRight));
                gy += gh;
            }
            lastX = gx; lastY = gy;
        }
        if (p.Trust != null && p.Trust.Rows.Count > 0)
        {
            var tx = groups.Count == 0 ? 400f : lastX;
            var ty = groups.Count == 0 ? GY : lastY + gh * 0.5f;
            if (ty + gh * 2f <= by - 4f)
            {
                var tc = ToneCol(p.Trust.Tone);
                L.Add(C(d.Ui.Trust, tx, ty + (gh - 18f) / 2f, GW - 96, Amber));
                var st = T(p.Trust.Verdict.ToUpperInvariant(), tx + GW - 104, ty + 2, 104, gh - 4, gfs - 1.5f, Bg, true, TextAnchor.MiddleCenter, tc);
                st.style.letterSpacing = 0.8f * S;
                L.Add(st);
                ty += gh;
                foreach (var r in p.Trust.Rows)
                {
                    if (ty + gh > by - 4f) break;
                    var rc = r.Tone == "info" ? Mute : ToneCol(r.Tone);
                    L.Add(B(tx, ty + gh - 1, GW, 1, new Color(1f, 1f, 1f, 0.045f)));
                    L.Add(B(tx, ty + gh / 2f - 4f, 8, 8, rc));
                    // Une valeur longue (« Observation nécessaire ») prend la place du libellé au lieu d'être coupée.
                    var vw = Math.Clamp(r.Value.Length * 7.6f + 8f, GW - 150f, GW - 96f);
                    L.Add(T(r.Label, tx + 16, ty, GW - vw - 18f, gh, gfs - 1.5f, Soft));
                    L.Add(T(r.Value, tx + GW - vw, ty, vw, gh, r.Value.Length > 14 ? gfs - 2.5f : gfs - 1f, r.Tone == "info" ? Mute : White, r.Tone != "info", TextAnchor.MiddleRight));
                    ty += gh;
                }
            }
        }
        var bx = 400f;
        if (d.Players.Count > 1)
        {
            var nw = 40f + d.Ui.Next.Length * 9f;
            var next = T(d.Ui.Next.ToUpperInvariant(), bx, by, nw, 36, 12.5f, Bg, true, TextAnchor.MiddleCenter, Amber);
            next.style.letterSpacing = 1.4f * S;
            next.pickingMode = PickingMode.Position;
            next.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select((_sel + 1) % Math.Max(1, d.Players.Count))));
            L.Add(next);
            bx += nw + 10f;
        }
        var gw = 40f + d.Ui.Game.Length * 9f;
        var game = T(d.Ui.Game.ToUpperInvariant(), bx, by, gw, 36, 12.5f, Ink, true, TextAnchor.MiddleCenter, new Color(0.027f, 0.043f, 0.063f, 0.7f));
        game.style.letterSpacing = 1.4f * S;
        game.pickingMode = PickingMode.Position;
        Border(game, Mute);
        game.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _gameView = true; _scanAt = 0f; }));
        L.Add(game);

        // Le duel au poste.
        const float DX = 1220f, DW = 500f;
        L.Add(C(d.Ui.Duel, DX, 14, DW, Amber));
        var duel = p.Duel;
        if (duel != null && duel.Rows.Count > 0)
        {
            L.Add(Face(p.Face, DX + 29, 44, 92, Head));
            L.Add(B(DX + 29, 136, 92, 3, Amber));
            L.Add(T(last.ToUpperInvariant(), DX - 10, 142, 170, 24, 17, White, true, TextAnchor.MiddleCenter));
            L.Add(T(d.Ui.Target, DX - 10, 164, 170, 16, 11, Soft, false, TextAnchor.MiddleCenter));
            L.Add(Face(p.OverFace, DX + DW - 121, 44, 92, Head));
            L.Add(B(DX + DW - 121, 136, 92, 3, Sky));
            var overLast = duel.Over.LastIndexOf(' ') > 0 ? duel.Over[(duel.Over.LastIndexOf(' ') + 1)..] : duel.Over;
            L.Add(T(overLast.ToUpperInvariant(), DX + DW - 160, 142, 170, 24, 17, White, true, TextAnchor.MiddleCenter));
            L.Add(T(duel.OverSub, DX + DW - 160, 164, 170, 16, 11, Soft, false, TextAnchor.MiddleCenter));
            L.Add(T(duel.Won.ToString(), DX + 150, 60, 80, 76, 60, Amber, true, TextAnchor.MiddleRight));
            L.Add(T("–", DX + 230, 60, 40, 76, 34, Mute, true, TextAnchor.MiddleCenter));
            L.Add(T(duel.Lost.ToString(), DX + 270, 60, 80, 76, 60, Sky, true, TextAnchor.MiddleLeft));
            var ry = 196f;
            const float BarW = 150f;
            var rivals = d.Players.Where(q => !ReferenceEquals(q, p) && q.Pos == p.Pos).Take(6).ToList();
            var rivalsH = rivals.Count > 0 ? 40f + rivals.Count * 34f : 0f;
            var RH = Math.Clamp((H - ry - 76f - rivalsH) / Math.Max(1, duel.Rows.Count), 27f, 44f);
            foreach (var r in duel.Rows)
            {
                L.Add(B(DX, ry, DW, 1, new Color(1f, 1f, 1f, 0.05f)));
                var aw = r.A > r.B; var bw = r.B > r.A;
                L.Add(T(r.A.ToString(), DX, ry, 28, RH, 16, aw ? White : bw ? Mute : Soft, true, TextAnchor.MiddleCenter));
                L.Add(B(DX + 36, ry + RH / 2f - 4f, BarW, 7, Track));
                var fa = BarW * Math.Clamp(r.A, 0, 20) / 20f;
                L.Add(B(DX + 36 + BarW - fa, ry + RH / 2f - 4f, fa, 7, aw ? Amber : Mute));
                L.Add(T(r.Label, DX + 36 + BarW, ry, DW - 2 * (36 + BarW), RH, 12.5f, new Color(0.65f, 0.69f, 0.73f, 1f), false, TextAnchor.MiddleCenter));
                L.Add(B(DX + DW - 36 - BarW, ry + RH / 2f - 4f, BarW, 7, Track));
                L.Add(B(DX + DW - 36 - BarW, ry + RH / 2f - 4f, BarW * Math.Clamp(r.B, 0, 20) / 20f, 7, bw ? Sky : Mute));
                L.Add(T(r.B.ToString(), DX + DW - 28, ry, 28, RH, 16, bw ? White : aw ? Mute : Soft, true, TextAnchor.MiddleCenter));
                ry += RH;
            }
            L.Add(B(DX, ry + 12, 3, 44, tone));
            var sum = T(duel.Summary, DX + 14, ry + 12, DW - 14, 44, 12.5f, new Color(0.9f, 0.92f, 0.94f, 1f), false, TextAnchor.MiddleLeft, new Color(0.027f, 0.043f, 0.063f, 0.75f));
            sum.style.whiteSpace = WhiteSpace.Normal;
            sum.style.paddingLeft = 10 * S; sum.style.paddingRight = 10 * S;
            L.Add(sum);
            // Les autres joueurs suivis au même poste : on compare sans changer d'écran.
            if (rivals.Count > 0 && ry + 70f + rivalsH <= H)
            {
                ry += 72f;
                L.Add(C(d.Ui.List + " · " + p.Pos, DX, ry, DW, Amber));
                ry += 26f;
                foreach (var q in rivals)
                {
                    var at = d.Players.IndexOf(q);
                    var row = B(DX, ry, DW, 32, new Color(1f, 1f, 1f, 0.03f));
                    row.pickingMode = PickingMode.Position;
                    row.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select(at)));
                    L.Add(row);
                    var qc = ToneCol(q.Tone);
                    L.Add(B(DX, ry, 3, 32, qc));
                    L.Add(Face(q.Face, DX + 10, ry + 2, 28, Head));
                    L.Add(T(q.Name, DX + 46, ry, 190, 32, 12.5f, White, true));
                    L.Add(T(q.Verdict.ToUpperInvariant(), DX + 240, ry, 110, 32, 10.5f, qc, true));
                    if (q.Duel != null) L.Add(T(q.Duel.Won + " – " + q.Duel.Lost, DX + 350, ry, 80, 32, 13, Ink, true, TextAnchor.MiddleCenter));
                    if (q.Grade.Length > 0) L.Add(T(q.Grade, DX + DW - 44, ry, 36, 32, 20, qc, true, TextAnchor.MiddleCenter));
                    ry += 34f;
                }
            }
        }
        else
        {
            var none = T(p.Line, DX, 44, DW, 60, 13, Soft, false, TextAnchor.UpperLeft);
            none.style.whiteSpace = WhiteSpace.Normal;
            L.Add(none);
        }

        // À droite : sa place sur le terrain, l'identité du club, l'argent.
        var RX = 1760f; var RW = 2258f - 18f - RX;
        L.Add(C(d.Ui.Pitch, RX, 14, RW, Amber));
        var ry2 = 44f;
        if (p.Pitch != null && p.Pitch.Slots.Count > 0)
        {
            const float PW = 460f, PH = 250f;
            var px = RX + (RW - PW) / 2f;
            L.Add(Img(B(px, ry2, PW, PH, Bg), Pitch()));
            for (var i = 0; i < p.Pitch.Slots.Count; i++)
            {
                var sl = p.Pitch.Slots[i];
                var v = Math.Clamp(sl.Y / 100f, 0.04f, 0.96f);
                var x = (px + PitchX(Math.Clamp(sl.X / 100f, 0f, 1f), v) * PW) * S;
                var y = (ry2 + v * PH) * S;
                if (i == p.Pitch.At)
                {
                    L.Add(Img(Box(x - 34 * S, y - 34 * S, 68 * S, 68 * S, Bg), Glow(), Amber));
                    L.Add(Dot(x, y, 20, Amber));
                }
                else L.Add(Dot(x, y, 12, new Color(0.87f, 0.9f, 0.94f, 1f)));
            }
            ry2 += PH + 6f;
            var lab = T(p.Pitch.Label.ToUpperInvariant(), RX, ry2, RW, 20, 13, Amber, true);
            lab.style.letterSpacing = 1.5f * S;
            L.Add(lab);
            ry2 += 34f;
        }
        if (d.Culture.Count > 0)
        {
            L.Add(C(d.CultureTitle, RX, ry2, RW, Amber));
            ry2 += 26f;
            for (var i = 0; i < p.Identity.Count && i < 5; i++)
            {
                var r = p.Identity[i];
                L.Add(B(RX, ry2, RW, 1, new Color(1f, 1f, 1f, 0.06f)));
                var sc = r.Ok == true ? Green : r.Ok == false ? Red : Mute;
                var st = T(r.Ok == true ? d.Ui.Yes : r.Ok == false ? d.Ui.No : "?", RX, ry2 + 9, 58, 26, 12, sc, true, TextAnchor.MiddleCenter);
                st.style.letterSpacing = 1.5f * S;
                Border(st, sc);
                L.Add(st);
                L.Add(T(r.Text, RX + 72, ry2 + 5, RW - 72, 18, 12, new Color(0.9f, 0.92f, 0.94f, 1f)));
                L.Add(T(r.Note, RX + 72, ry2 + 23, RW - 72, 16, 11, Soft));
                ry2 += 44f;
            }
            ry2 += 14f;
        }
        // Pourquoi cette note : les parts du jugement de l'adjoint, en barres sur 100.
        var parts = p.Parts.Split('·').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        if (parts.Count > 0 && ry2 < H - 60f - parts.Count * 30f)
        {
            L.Add(C(d.Ui.Adjoint + (p.Grade.Length > 0 ? " · " + d.Ui.Grade.Replace("{0}", p.Grade) : ""), RX, ry2, RW, Amber));
            ry2 += 26f;
            foreach (var part in parts)
            {
                var sp = part.LastIndexOf(' ');
                var num = sp > 0 && float.TryParse(part[(sp + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : -1f;
                var lbl = num >= 0 ? part[..sp] : part;
                L.Add(T(lbl, RX, ry2, 190, 24, 12, Ink));
                if (num >= 0)
                {
                    var bc = num >= 80f ? Green : num >= 60f ? Amber : Red;
                    L.Add(B(RX + 196, ry2 + 9, RW - 250, 7, Track));
                    L.Add(B(RX + 196, ry2 + 9, (RW - 250) * Math.Clamp(num, 0f, 100f) / 100f, 7, bc));
                    L.Add(T(num.ToString("0"), RX + RW - 46, ry2, 46, 24, 15, White, true, TextAnchor.MiddleRight));
                }
                ry2 += 30f;
            }
            ry2 += 14f;
        }
        if (ry2 < H - 90f && (p.Price.Length > 0 || p.Money.Wage.Length > 0))
        {
            L.Add(C(d.Ui.Money, RX, ry2, RW, Amber));
            ry2 += 24f;
            if (p.Price.Length > 0)
            {
                L.Add(T(p.Price, RX, ry2, RW, 30, 22, p.PriceTone == "bad" ? Red : White, true));
                L.Add(T(p.Money.Budget, RX, ry2, RW, 30, 11, Soft, false, TextAnchor.MiddleRight));
                ry2 += 32f;
                if (p.Money.Share.HasValue)
                {
                    L.Add(B(RX, ry2, RW, 8, Track));
                    L.Add(B(RX, ry2, Math.Max(4f, RW * Math.Clamp(p.Money.Share.Value, 0f, 1f)), 8, p.PriceTone == "bad" ? Red : Green));
                    ry2 += 18f;
                }
            }
            if (p.Money.Wage.Length > 0) L.Add(T(p.Money.Wage, RX, ry2, RW, 22, 12.5f, Ink));
        }
    }

    VisualElement Dot(float x, float y, float size, Color c)
    {
        var e = Box(x - size * S / 2f, y - size * S / 2f, size * S, size * S, c);
        Affiche.Round(e, size * S / 2f);
        return e;
    }

    void Select(int at)
    {
        _sel = at;
        _shown = null;      // redessiner au prochain passage
        _scanAt = 0f;
    }

    internal static VisualElement Box(float x, float y, float w, float h, Color c)
    {
        var b = new VisualElement { pickingMode = PickingMode.Ignore };
        b.style.position = Position.Absolute;
        b.style.left = x; b.style.top = y; b.style.width = w; b.style.height = h;
        b.style.backgroundColor = c;
        return b;
    }

    internal static Label Txt(string t, float x, float y, float w, float h, int size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, Color? fill = null)
    {
        var l = Affiche.Text(t, size, c, bold);
        l.pickingMode = PickingMode.Ignore;
        l.style.position = Position.Absolute;
        l.style.left = x; l.style.top = y; l.style.width = w; l.style.height = h;
        l.style.whiteSpace = WhiteSpace.NoWrap;
        l.style.overflow = Overflow.Hidden;
        l.style.unityTextAlign = align;
        if (fill.HasValue) l.style.backgroundColor = fill.Value;
        if (Affiche.FontSource != null)
        {
            try { l.style.unityFontDefinition = Affiche.FontSource.resolvedStyle.unityFontDefinition; } catch { }
        }
        return l;
    }

    internal static void Border(VisualElement e, Color c)
    {
        e.style.borderLeftWidth = 1; e.style.borderRightWidth = 1; e.style.borderTopWidth = 1; e.style.borderBottomWidth = 1;
        e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
    }

    // Écran du jeu affiché : une pastille ambre, en bas à droite, ramène notre vue.
    void Pill(VisualElement root, VisualElement body, RecruitData d)
    {
        if (_pill != null && _pill.panel != null) return;
        DropPill();
        var pw = 30f + d.Ui.Back.Length * 7.6f;
        var p = Txt(d.Ui.Back, 0, 0, pw, 28, 12, Bg, true, TextAnchor.MiddleCenter, Amber);
        p.name = "FMImmersionRecrueRetour";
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
        Plugin.Log.LogWarning($"Recrutement : erreur {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10) { _stopped = true; Plugin.Log.LogError("Recrutement : trop d'erreurs, vue arrêtée, le jeu reste d'origine."); }
    }
}

sealed class RecruitData
{
    public string Title { get; init; } = "";
    public string Lead { get; init; } = "";
    public string CultureTitle { get; init; } = "";
    public List<string> Culture { get; init; } = new();
    public string Tint { get; init; } = "";
    public List<RecruitPlayer> Players { get; init; } = new();
    public RecruitUi Ui { get; init; } = new();

    /// <summary>Bornes : la vue n'a pas d'ascenseur.</summary>
    internal void Trim()
    {
        if (Culture.Count > 8) Culture.RemoveRange(8, Culture.Count - 8);
        if (Players.Count > 20) Players.RemoveRange(20, Players.Count - 20);
        foreach (var p in Players)
        {
            if (p.Identity.Count > 8) p.Identity.RemoveRange(8, p.Identity.Count - 8);
            if (p.Chips.Count > 8) p.Chips.RemoveRange(8, p.Chips.Count - 8);
            if (p.Duel != null && p.Duel.Rows.Count > 14) p.Duel.Rows.RemoveRange(14, p.Duel.Rows.Count - 14);
            if (p.Pitch != null && p.Pitch.Slots.Count > 11) p.Pitch.Slots.RemoveRange(11, p.Pitch.Slots.Count - 11);
        }
    }
}

sealed class RecruitPlayer
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Sub { get; init; } = "";
    public string Pos { get; init; } = "";
    public string Tone { get; init; } = "info";
    public string Verdict { get; init; } = "";
    public string Line { get; init; } = "";
    public string Grade { get; init; } = "";
    public string Parts { get; init; } = "";
    public List<RecruitRule> Identity { get; init; } = new();
    public string Price { get; init; } = "";
    public string PriceTone { get; init; } = "info";
    public string Face { get; init; } = "";
    public string OverFace { get; init; } = "";
    public List<string> Chips { get; init; } = new();
    public RecruitDuel? Duel { get; init; }
    public RecruitPitch? Pitch { get; init; }
    public RecruitMoney Money { get; init; } = new();
    /// <summary>Tous ses attributs par famille, face au joueur du duel (0.17.0).</summary>
    public List<RecruitAttrGroup> Attrs { get; init; } = new();
    /// <summary>« Peut-on compter sur lui ? » (0.17.0).</summary>
    public RecruitTrust? Trust { get; init; }
}

sealed class RecruitDuel
{
    public string Over { get; init; } = "";
    public string OverSub { get; init; } = "";
    public List<RecruitDuelRow> Rows { get; init; } = new();
    public int Won { get; init; }
    public int Lost { get; init; }
    public string Summary { get; init; } = "";
}

sealed class RecruitDuelRow
{
    public string Label { get; init; } = "";
    public int A { get; init; }
    public int B { get; init; }
}

sealed class RecruitAttrGroup
{
    public string Group { get; init; } = "";
    public List<RecruitAttr> Rows { get; init; } = new();
}

sealed class RecruitAttr
{
    public string Label { get; init; } = "";
    public int A { get; init; }
    public int? B { get; init; }
    public bool Key { get; init; }
}

sealed class RecruitTrust
{
    public string Verdict { get; init; } = "";
    public string Tone { get; init; } = "info";
    public List<RecruitTrustRow> Rows { get; init; } = new();
}

sealed class RecruitTrustRow
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
    public string Tone { get; init; } = "info";
}

sealed class RecruitPitch
{
    public List<RecruitSpot> Slots { get; init; } = new();
    public int At { get; init; } = -1;
    public string Label { get; init; } = "";
}

sealed class RecruitSpot
{
    public float X { get; init; }
    public float Y { get; init; }
}

sealed class RecruitMoney
{
    public float? Share { get; init; }
    public string Budget { get; init; } = "";
    public string Wage { get; init; } = "";
}

sealed class RecruitRule
{
    public string Text { get; init; } = "";
    public bool? Ok { get; init; }
    public string Note { get; init; } = "";
}

sealed class RecruitUi
{
    public string Fits { get; init; } = "";
    public string Identity { get; init; } = "";
    public string Price { get; init; } = "";
    public string Game { get; init; } = "";
    public string Back { get; init; } = "";
    public string Empty { get; init; } = "";
    public string Duel { get; init; } = "";
    public string Target { get; init; } = "";
    public string Pitch { get; init; } = "";
    public string Money { get; init; } = "";
    public string Next { get; init; } = "";
    public string List { get; init; } = "";
    public string Yes { get; init; } = "";
    public string No { get; init; } = "";
    public string Trust { get; init; } = "";
    public string Adjoint { get; init; } = "";
    public string Grade { get; init; } = "";
}
