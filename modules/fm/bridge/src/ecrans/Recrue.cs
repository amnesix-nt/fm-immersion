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
    int _facesRev, _scoutRev;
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
        var redraw = _layer == null || _layer.panel == null || !ReferenceEquals(_shown, d) || Math.Abs(bb.width - _w) > 1f || Math.Abs(bb.height - _h) > 1f || _facesRev != Faces.Revision || _scoutRev != GameScout.Rev;
        if (!redraw) return;
        if (Affiche.FontSource == null || Affiche.FontSource.panel == null)
        {
            var title = GameUi.Child(root, "MenuTitle");
            var buttons = title == null ? null : GameUi.Find(title, "ManagingClubButtons", 0);
            var sample = buttons == null ? null : GameUi.Find(buttons, "text", 0);
            if (sample != null) Affiche.FontSource = sample;
        }
        Detach();
        _w = bb.width; _h = bb.height; _shown = d; _facesRev = Faces.Revision; _scoutRev = GameScout.Rev;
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

    VisualElement Face(string path, float x, float y, float size, Color back, string name = "")
    {
        var f = B(x, y, size, size, back);
        var tex = Faces.Get(path);
        // Sans photo dans le pack : ses initiales, pour ne pas laisser un carré vide.
        if (tex == null && name.Length > 0)
        {
            var w = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var ini = (w.Length > 1 ? w[0][..1] + w[^1][..1] : name[..Math.Min(2, name.Length)]).ToUpperInvariant();
            f.Add(T(ini, 0, 0, size, size, size * 0.34f, Dim, true, TextAnchor.MiddleCenter));
        }
        if (tex != null)
        {
            f.style.backgroundImage = new StyleBackground(tex);
            f.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
        }
        return f;
    }

    /// <summary>Couleur d'une conclusion : « info » reste bleu (une doublure possible n'est pas un inconnu).</summary>
    static Color TC2(string tone) => ToneCol(tone);

    static Color TC(string tone) => tone == "info" ? Mute : ToneCol(tone);

    /// <summary>Un bloc de preuves : titre, verdict en tampon, puis une ligne par fait (pastille, libellé, valeur).</summary>
    float Proof(VisualElement L, string title, string verdict, string tone, List<RecruitTrustRow> rows, float x, float y, float w, float rh, float H)
    {
        if (y + rh * 2f > H) return y;
        var fsz = rh >= 27f ? 13f : 12f;
        L.Add(C(title, x, y + (rh - 18f) / 2f, w - 190, Amber));
        var st = T(verdict.ToUpperInvariant(), x + w - 190, y + 2, 190, rh - 4, fsz - 1.5f, Bg, true, TextAnchor.MiddleCenter, TC(tone));
        st.style.letterSpacing = 0.8f * S;
        L.Add(st);
        L.Add(B(x, y + rh - 1, w, 1, new Color(1f, 0.71f, 0.278f, 0.35f)));
        y += rh;
        foreach (var r in rows)
        {
            if (y + rh > H) break;
            L.Add(B(x, y + rh - 1, w, 1, new Color(1f, 1f, 1f, 0.045f)));
            L.Add(B(x, y + rh / 2f - 4f, 8, 8, TC(r.Tone)));
            L.Add(T(r.Label, x + 16, y, 170, rh, fsz - 0.5f, Soft));
            L.Add(T(r.Value, x + 190, y, w - 190, rh, fsz, r.Tone == "info" ? Mute : White, r.Tone != "info", TextAnchor.MiddleRight));
            y += rh;
        }
        return y;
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
        // À gauche : la liste.
        // Rangée par poste (0.19.0) : un bandeau par poste avec le joueur d'en face chez nous, puis les cibles du poste.
        const float RailW = 370f, HeadH = 22f;
        L.Add(B(0, 0, RailW, H, new Color(0.02f, 0.031f, 0.047f, 0.93f)));
        L.Add(B(RailW, 0, 1, H, Rule));
        L.Add(C(d.Ui.List, 16, 12, 200, Amber));
        var nGroups = 0;
        for (var k = 0; k < d.Players.Count; k++) if (k == 0 || d.Players[k].Pos != d.Players[k - 1].Pos) nGroups++;
        var CardH = Math.Clamp((H - 40f - nGroups * HeadH) / Math.Max(1, d.Players.Count), 48f, 70f);
        var fs = CardH - 10f;
        var cy = 38f;
        for (var k = 0; k < d.Players.Count; k++)
        {
            var q = d.Players[k];
            if (k == 0 || q.Pos != d.Players[k - 1].Pos)
            {
                if (cy + HeadH + CardH > H) break;
                var n = d.Players.Count(z => z.Pos == q.Pos);
                L.Add(B(0, cy, RailW, HeadH, new Color(1f, 0.71f, 0.278f, 0.10f)));
                L.Add(B(0, cy, RailW, 1, new Color(1f, 0.71f, 0.278f, 0.45f)));
                var ph = T((q.Pos.Length > 0 ? q.Pos : "?").ToUpperInvariant(), 16, cy, 110, HeadH, 12, Amber, true);
                ph.style.letterSpacing = 1.6f * S;
                L.Add(ph);
                var over = q.Duel?.Over ?? "";
                if (over.Length > 0) L.Add(T(d.Ui.Duel.Length > 0 ? "vs " + over : over, 120, cy, 190, HeadH, 10.5f, Soft));
                L.Add(T(n.ToString(), RailW - 50, cy, 38, HeadH, 11, Soft, true, TextAnchor.MiddleRight));
                cy += HeadH;
            }
            if (cy + CardH > H) break;
            var on = k == _sel;
            var card = B(0, cy, RailW, CardH, on ? new Color(1f, 0.71f, 0.278f, 0.14f) : new Color(0f, 0f, 0f, 0f));
            card.pickingMode = PickingMode.Position;
            var at = k;
            card.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select(at)));
            L.Add(card);
            L.Add(B(0, cy + CardH - 1, RailW, 1, new Color(1f, 1f, 1f, 0.05f)));
            if (on) L.Add(B(0, cy, 3, CardH, Amber));
            var qt = ToneCol(q.Tone);
            L.Add(Face(q.Face, 14, cy + 5, fs, Head, q.Name));
            var tx0 = 14f + fs + 10f;
            var l1 = (CardH - 44f) / 2f;
            L.Add(T(q.Name, tx0, cy + l1, 232f - tx0, 16, 12.5f, White, true));
            if (q.Price.Length > 0) L.Add(T(q.Price, 214, cy + l1, 80, 16, 11, q.PriceTone == "bad" ? Red : Soft, true, TextAnchor.MiddleRight));
            L.Add(T(q.Sub, tx0, cy + l1 + 15, 312f - tx0, 14, 10, Soft));
            // Troisième ligne : la conclusion de l'adjoint (0.20.0), puis ce qu'il apporte au onze. Une seule couleur
            // par joueur, celle de la conclusion : avant, la lettre de projet prenait la couleur d'un autre jugement.
            var mark = q.Call != null && q.Call.Label.Length > 0 ? TC2(q.Call.Tone) : q.Worth != null ? TC2(q.Worth.Tone) : qt;
            var l3 = q.Call != null && q.Call.Label.Length > 0 ? q.Call.Label : q.Worth != null && q.Worth.Verdict.Length > 0 ? q.Worth.Verdict : q.Verdict;
            var vl = T(l3.ToUpperInvariant(), tx0, cy + l1 + 30, 150, 13, 9.5f, mark, true);
            vl.style.letterSpacing = 1.1f * S;
            L.Add(vl);
            var seen = RecruitChoices.Watched(q.Id);
            if (seen) { L.Add(T("· " + d.Ui.Watched.ToUpperInvariant(), tx0 + l3.Length * 6.6f + 12f, cy + l1 + 30, 130, 13, 9.5f, Sky, true)); L.Add(B(3, cy, 3, CardH, Sky)); }
            else if (l3 != q.Verdict) L.Add(T("· " + q.Verdict, tx0 + l3.Length * 6.6f + 12f, cy + l1 + 30, 120, 13, 9.5f, Soft));
            var big = q.Worth != null && q.Worth.Fit.Length > 0 ? q.Worth.Fit : q.Grade;
            if (big.Length > 0) L.Add(T(big, 300, cy + (CardH - 40f) / 2f, 60, 40, big.Length > 2 ? 19 : 26, mark, true, TextAnchor.MiddleCenter));
            // Le liseré de droite dit la fiabilité.
            if (q.Trust != null) L.Add(B(RailW - 4, cy + 6, 3, CardH - 12, q.Trust.Tone == "info" ? Mute : ToneCol(q.Trust.Tone)));
            cy += CardH;
        }

        // 0.21.0, « les besoins d'abord » : au-dessus de la fiche, les onze postes du onze, ce que vaut chaque titulaire,
        // le poste à renforcer d'abord et la meilleure piste de la liste. Un clic sur un poste ouvre cette piste.
        if (d.Needs != null && d.Needs.Items.Count > 0)
        {
            const float NX = 400f, NR = 2240f, NY = 34f, NH = 60f;
            var nt = C(d.Needs.Title, NX, 8, 280, Amber);
            L.Add(nt);
            L.Add(T(d.Needs.Lead, NX + 290, 6, NR - NX - 290, 22, 13, White, true));
            var nn = d.Needs.Items.Count;
            var tw = (NR - NX - (nn - 1) * 6f) / nn;
            for (var i = 0; i < nn; i++)
            {
                var nd = d.Needs.Items[i];
                var nx = NX + i * (tw + 6f);
                var calm = nd.Tone == "good";
                var nc = calm ? Mute : ToneCol(nd.Tone);
                var here = nd.Pos == p.Pos;
                var tile = B(nx, NY, tw, NH, here ? new Color(1f, 0.71f, 0.278f, 0.13f) : new Color(0.027f, 0.043f, 0.063f, 0.82f));
                var target = nd.Lead != null ? d.Players.FindIndex(z => z.Id == nd.Lead.Id) : d.Players.FindIndex(z => z.Pos == nd.Pos);
                if (target >= 0)
                {
                    tile.pickingMode = PickingMode.Position;
                    var go = target;
                    tile.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select(go)));
                }
                L.Add(tile);
                L.Add(B(nx, NY, tw, 3, nc));
                var np = T(nd.Pos.ToUpperInvariant(), nx + 8, NY + 6, 70, 14, 10.5f, Amber, true);
                np.style.letterSpacing = 1.4f * S;
                L.Add(np);
                if (nd.Prio is >= 1 and <= 3)
                {
                    var pr = T("N° " + nd.Prio, nx + tw - 46, NY + 7, 40, 14, 9.5f, Bg, true, TextAnchor.MiddleCenter, nc);
                    L.Add(pr);
                }
                L.Add(T(nd.Name.Length > 0 ? nd.Name : "—", nx + 8, NY + 21, tw - 62, 20, 13, calm ? Ink : White, !calm));
                if (nd.Fit.Length > 0) L.Add(T(nd.Fit, nx + tw - 58, NY + 20, 52, 22, 17, calm ? Soft : nc, true, TextAnchor.MiddleRight));
                // Une seule ligne sous le nom : la piste qui ferait mieux, sinon l'alerte de doublure, sinon rien.
                if (nd.Lead != null && nd.Lead.Tone != "bad") L.Add(T(nd.Lead.Gain + " " + nd.Lead.Name, nx + 8, NY + 42, tw - 14, 14, 10.5f, ToneCol(nd.Lead.Tone), true));
                else if (nd.BackupTone == "bad") L.Add(T(nd.Backup, nx + 8, NY + 42, tw - 14, 14, 10.5f, Red));
                else if (!calm) L.Add(T(d.Needs.None, nx + 8, NY + 42, tw - 14, 14, 10.5f, Mute));
            }
            // Tout ce qui suit (la fiche) descend sous la bande.
            const float Y0 = 104f;
            var sheet = B(0, Y0, 2258, H - Y0, new Color(0f, 0f, 0f, 0f));
            L.Add(sheet);
            L = sheet;
            H -= Y0;
        }

        // 0.20.0, « trois questions » : un bandeau (qui est-il, la décision en cinq tuiles), puis trois colonnes qui
        // répondent chacune à une question : est-ce un bon coup, est-il meilleur que le mien, peut-on le prendre.
        var soft = new Color(0.9f, 0.92f, 0.94f, 1f);
        var panel = new Color(0.027f, 0.043f, 0.063f, 0.82f);

        // --- Le bandeau ---
        L.Add(Face(p.Face, 400, 12, 100, new Color(1f, 1f, 1f, 0.03f), p.Name));
        var cut = p.Name.LastIndexOf(' ');
        var first = cut > 0 ? p.Name[..cut] : "";
        var last = cut > 0 ? p.Name[(cut + 1)..] : p.Name;
        if (first.Length > 0) L.Add(T(first.ToUpperInvariant(), 514, 8, 300, 20, 14, new Color(0.62f, 0.79f, 0.93f, 1f), true));
        var size = Math.Min(42f, 300f / Math.Max(1, last.Length) / 0.6f);
        L.Add(T(last.ToUpperInvariant(), 512, first.Length > 0 ? 24 : 12, 310, 48, size, White, true));
        // Ce qu'il apporte au onze, en pastille, puis ses étiquettes sur la même ligne.
        var head = p.Verdict + (p.Pos.Length > 0 ? " · " + p.Pos : "");
        var vw = Math.Min(240f, 20f + head.Length * 8f);
        var vd = T(head.ToUpperInvariant(), 514, 66, vw, 22, 12, Bg, true, TextAnchor.MiddleCenter, tone);
        vd.style.letterSpacing = 1f * S;
        L.Add(vd);
        var cx = 514f;
        foreach (var chip in p.Chips.Take(5))
        {
            var cw = 14f + Math.Min(chip.Length, 20) * 6f;
            if (cx + cw > 826f) break;
            var c = T(chip, cx, 92, cw, 20, 10, Ink, false, TextAnchor.MiddleCenter, panel);
            Border(c, new Color(0.165f, 0.212f, 0.267f, 1f));
            L.Add(c);
            cx += cw + 4f;
        }
        // La conclusion de l'adjoint (0.20.0) : une consigne, en bloc plein, et sa raison. Sans elle, sa phrase.
        if (p.Call != null && p.Call.Label.Length > 0)
        {
            var cc = TC2(p.Call.Tone);
            L.Add(B(838, 12, 300, 100, new Color(cc.r, cc.g, cc.b, 0.16f)));
            L.Add(B(838, 12, 5, 100, cc));
            var ct = T(d.Ui.Adjoint.ToUpperInvariant(), 856, 18, 270, 14, 9.5f, Soft, true);
            ct.style.letterSpacing = 1.8f * S;
            L.Add(ct);
            L.Add(T(p.Call.Label.ToUpperInvariant(), 856, 32, 276, 36, p.Call.Label.Length > 14 ? 20 : 26, cc, true));
            var why = T(p.Call.Why, 856, 68, 274, 40, 11.5f, soft, false, TextAnchor.UpperLeft);
            why.style.whiteSpace = WhiteSpace.Normal;
            L.Add(why);
        }
        else
        {
            var say = T("« " + p.Line + " »", 838, 14, 296, 96, 12.5f, soft, false, TextAnchor.UpperLeft);
            say.style.unityFontStyleAndWeight = FontStyle.Italic;
            say.style.whiteSpace = WhiteSpace.Normal;
            L.Add(say);
        }

        // La décision : cinq réponses courtes et colorées, chacune avec sa raison en petit.
        var keys = new List<(string Label, string Value, string Why, Color Col)>();
        if (p.Worth != null && p.Worth.Fit.Length > 0) keys.Add((d.Ui.KLevel, p.Worth.Fit, p.Worth.Rows.Count > 0 ? p.Worth.Rows[0].Value : "", p.Worth.Rows.Count > 0 ? TC(p.Worth.Rows[0].Tone) : Sky));
        if (p.Worth != null && p.Worth.Verdict.Length > 0) keys.Add((d.Ui.KWorth, p.Worth.Verdict, p.Price, TC(p.Worth.Tone)));
        if (p.Trust != null && p.Trust.Verdict.Length > 0)
        {
            var worst = p.Trust.Rows.FirstOrDefault(r => r.Tone == "bad") ?? p.Trust.Rows.FirstOrDefault(r => r.Tone == "warn");
            keys.Add((d.Ui.KTrust, p.Trust.Verdict, worst != null ? worst.Label + " : " + worst.Value : "", TC(p.Trust.Tone)));
        }
        if (p.Grade.Length > 0) keys.Add((d.Ui.KProject, p.Grade, "", p.Grade is "A" or "B" ? Green : p.Grade == "C" ? Amber : Red));
        if (p.Identity.Count > 0)
        {
            var ok = p.Identity.Count(r => r.Ok == true); var no = p.Identity.Count(r => r.Ok == false);
            if (ok + no > 0) keys.Add((d.Ui.KIdentity, ok + " / " + (ok + no), "", no > ok ? Red : no > 0 ? Amber : Green));
        }
        const float KX = 1150f, KR = 2240f;
        if (keys.Count > 0)
        {
            var kw = (KR - KX - (keys.Count - 1) * 8f) / keys.Count;
            for (var i = 0; i < keys.Count; i++)
            {
                var kx = KX + i * (kw + 8f);
                L.Add(B(kx, 12, kw, 100, panel));
                L.Add(B(kx, 12, kw, 4, keys[i].Col));
                var kl = T(keys[i].Label.ToUpperInvariant(), kx + 12, 22, kw - 24, 14, 10, Soft, true);
                kl.style.letterSpacing = 1.8f * S;
                L.Add(kl);
                var len = keys[i].Value.Length;
                var kv = T(len > 12 ? keys[i].Value : keys[i].Value.ToUpperInvariant(), kx + 12, 38, kw - 24, 44, len <= 5 ? 32 : len <= 12 ? 20 : 14.5f, keys[i].Col, true);
                kv.style.whiteSpace = WhiteSpace.Normal;
                L.Add(kv);
                if (keys[i].Why.Length > 0) L.Add(T(keys[i].Why, kx + 12, 86, kw - 24, 18, 10.5f, Soft));
            }
        }
        L.Add(B(400, 122, KR - 400, 1, Rule));

        const float Top = 134f;
        var by = H - 50f;

        // --- Colonne 1 : est-ce un bon coup ? Son niveau chez nous, ses stats de match, la note de l'adjoint. ---
        const float AX = 400f, AW = 540f;
        var ay = Top;
        if (p.Worth != null && p.Worth.Rows.Count > 0) ay = Proof(L, d.Ui.Worth, p.Worth.Verdict, p.Worth.Tone, p.Worth.Rows, AX, ay, AW, 27f, H) + 18f;
        if (p.Data != null && p.Data.Rows.Count > 0)
        {
            L.Add(C(d.Ui.Data, AX, ay + 4, 230, Amber));
            L.Add(T(p.Data.Minutes, AX + 230, ay + 4, AW - 230, 18, 11, Soft, false, TextAnchor.MiddleRight));
            L.Add(B(AX, ay + 26, AW, 1, new Color(1f, 0.71f, 0.278f, 0.35f)));
            ay += 28f;
            var room = by + 40f - ay - (p.Parts.Length > 0 ? 160f : 0f);
            var SR = Math.Clamp(room / Math.Max(1, Math.Min(12, p.Data.Rows.Count)), 19f, 26f);
            foreach (var r in p.Data.Rows.Take(12))
            {
                if (ay + SR > H) break;
                var sc = r.Tone == "good" ? Green : r.Tone == "bad" ? Red : White;
                L.Add(B(AX, ay + SR - 1, AW, 1, new Color(1f, 1f, 1f, 0.045f)));
                L.Add(T(r.Label, AX, ay, 200, SR, 12, Soft));
                L.Add(T(r.Value, AX + 200, ay, 70, SR, 13, sc, true, TextAnchor.MiddleRight));
                if (r.Rank.HasValue)
                {
                    var bw = AW - 290f;
                    L.Add(B(AX + 290, ay + SR / 2f - 3f, bw, 6, Track));
                    L.Add(B(AX + 290, ay + SR / 2f - 3f, Math.Max(3f, bw * Math.Clamp(r.Rank.Value, 0f, 1f)), 6, r.Tone == "good" ? Green : r.Tone == "bad" ? Red : Sky));
                    L.Add(B(AX + 290 + bw / 2f, ay + SR / 2f - 5f, 1, 10, Mute));
                }
                ay += SR;
            }
            ay += 18f;
        }
        else if (p.Pitch != null && p.Pitch.Slots.Count > 0 && ay + 250f < H)
        {
            // Pas de stats de match lues : sa place dans le onze, pour ne pas laisser de vide.
            L.Add(C(d.Ui.Pitch + (p.Pitch.Label.Length > 0 ? " · " + p.Pitch.Label : ""), AX, ay + 4, AW, Amber));
            ay += 30f;
            const float PW = 400f, PH = 210f;
            var px = AX + (AW - PW) / 2f;
            L.Add(Img(B(px, ay, PW, PH, Bg), Pitch()));
            for (var i = 0; i < p.Pitch.Slots.Count; i++)
            {
                var sl = p.Pitch.Slots[i];
                var v = Math.Clamp(sl.Y / 100f, 0.04f, 0.96f);
                var x = (px + PitchX(Math.Clamp(sl.X / 100f, 0f, 1f), v) * PW) * S;
                var y = (ay + v * PH) * S;
                if (i == p.Pitch.At)
                {
                    L.Add(Img(Box(x - 30 * S, y - 30 * S, 60 * S, 60 * S, Bg), Glow(), Amber));
                    L.Add(Dot(x, y, 18, Amber));
                }
                else L.Add(Dot(x, y, 11, new Color(0.87f, 0.9f, 0.94f, 1f)));
            }
            ay += PH + 18f;
        }
        // Pourquoi cette note de projet : les parts du jugement de l'adjoint, en barres sur 100.
        var parts = p.Parts.Split('·').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
        if (parts.Count > 0 && ay + 30f + parts.Count * 28f <= H)
        {
            L.Add(C(d.Ui.Adjoint + (p.Grade.Length > 0 ? " · " + d.Ui.Grade.Replace("{0}", p.Grade) : ""), AX, ay + 4, AW, Amber));
            L.Add(B(AX, ay + 26, AW, 1, new Color(1f, 0.71f, 0.278f, 0.35f)));
            ay += 30f;
            foreach (var part in parts)
            {
                var sp = part.LastIndexOf(' ');
                var num = sp > 0 && float.TryParse(part[(sp + 1)..], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : -1f;
                var lbl = num >= 0 ? part[..sp] : part;
                L.Add(T(lbl, AX, ay, 200, 24, 12, Soft));
                if (num >= 0)
                {
                    var bc = num >= 80f ? Green : num >= 60f ? Amber : Red;
                    L.Add(T(num.ToString("0"), AX + 200, ay, 70, 24, 13, White, true, TextAnchor.MiddleRight));
                    L.Add(B(AX + 290, ay + 9, AW - 290, 6, Track));
                    L.Add(B(AX + 290, ay + 9, (AW - 290) * Math.Clamp(num, 0f, 100f) / 100f, 6, bc));
                }
                ay += 28f;
            }
        }

        // --- Colonne 2 : est-il meilleur que le mien ? Le score du duel, puis tous les attributs face à lui. ---
        const float DX = 968f, DW = 800f;
        L.Add(B(DX - 14, Top, 1, H - Top, Rule));
        var duel = p.Duel;
        var GY = Top;
        if (duel != null && duel.Rows.Count > 0)
        {
            var overLast = duel.Over.LastIndexOf(' ') > 0 ? duel.Over[(duel.Over.LastIndexOf(' ') + 1)..] : duel.Over;
            L.Add(C(d.Ui.Duel, DX, Top + 4, 260, Amber));
            L.Add(Face(p.Face, DX + 270, Top - 2, 40, Head, p.Name));
            L.Add(T(last.ToUpperInvariant(), DX + 318, Top - 2, 130, 40, 14, White, true));
            L.Add(T(duel.Won.ToString(), DX + 440, Top - 6, 50, 48, 34, Amber, true, TextAnchor.MiddleRight));
            L.Add(T("–", DX + 492, Top - 6, 26, 48, 22, Mute, true, TextAnchor.MiddleCenter));
            L.Add(T(duel.Lost.ToString(), DX + 520, Top - 6, 50, 48, 34, Sky, true, TextAnchor.MiddleLeft));
            L.Add(T(overLast.ToUpperInvariant(), DX + 572, Top - 2, 180, 24, 14, White, true, TextAnchor.MiddleRight));
            L.Add(T(duel.OverSub, DX + 572, Top + 20, 180, 16, 10.5f, Soft, false, TextAnchor.MiddleRight));
            L.Add(Face(p.OverFace, DX + DW - 40, Top - 2, 40, Head, duel.Over));
            L.Add(B(DX, Top + 46, 3, 30, tone));
            var sum = T(duel.Summary, DX + 12, Top + 46, DW - 12, 30, 12.5f, soft, false, TextAnchor.MiddleLeft, panel);
            sum.style.paddingLeft = 10 * S;
            L.Add(sum);
            GY = Top + 88f;
        }
        var groups = p.Attrs.Take(3).ToList();
        var slots = Math.Max(15, groups.Count == 0 ? 15 : groups.Max(g => g.Rows.Count) + 1);
        var gh = Math.Clamp((H - 8f - GY) / slots, 19f, 34f);
        var gfs = gh >= 28f ? 14f : gh >= 23f ? 13f : 12f;
        const float GW = 256f;
        for (var gi = 0; gi < groups.Count; gi++)
        {
            var g = groups[gi];
            var gx = DX + gi * (GW + 16f);
            L.Add(C(g.Group, gx, GY + (gh - 18f) / 2f, GW, Amber));
            L.Add(B(gx, GY + gh - 1, GW, 1, new Color(1f, 0.71f, 0.278f, 0.35f)));
            var gy = GY + gh;
            foreach (var r in g.Rows)
            {
                if (gy + gh > H) break;
                L.Add(B(gx, gy + gh - 1, GW, 1, new Color(1f, 1f, 1f, 0.045f)));
                if (r.Key) L.Add(B(gx, gy + gh / 2f - 3f, 6, 6, Amber));
                L.Add(T(r.Label, gx + 12, gy, GW - 100, gh, gfs, r.Key ? White : Soft, r.Key));
                var better = r.B.HasValue && r.A > r.B.Value; var worse = r.B.HasValue && r.A < r.B.Value;
                var fill = better ? new Color(0.18f, 0.62f, 0.38f, 0.30f) : worse ? new Color(0.85f, 0.24f, 0.24f, 0.30f) : new Color(0f, 0f, 0f, 0f);
                L.Add(T(r.A.ToString(), gx + GW - 86, gy + 2, 40, gh - 4, gfs + 1.5f, better ? Green : worse ? Red : White, true, TextAnchor.MiddleCenter, fill));
                if (r.B.HasValue) L.Add(T(r.B.Value.ToString(), gx + GW - 38, gy, 34, gh, gfs - 1f, Mute, false, TextAnchor.MiddleRight));
                gy += gh;
            }
        }
        if (groups.Count == 0)
        {
            var none = T(p.Line, DX, GY, DW, 60, 13, Soft, false, TextAnchor.UpperLeft);
            none.style.whiteSpace = WhiteSpace.Normal;
            L.Add(none);
        }

        // --- Colonne 3 : peut-on le prendre ? Sa fiabilité, l'identité du club, l'argent. ---
        const float RX = 1796f; var RW = KR - RX;
        L.Add(B(RX - 14, Top, 1, H - Top, Rule));
        var ry2 = Top;
        if (p.Trust != null && p.Trust.Rows.Count > 0) ry2 = Proof(L, d.Ui.Trust, p.Trust.Verdict, p.Trust.Tone, p.Trust.Rows, RX, ry2, RW, 27f, H) + 18f;
        if (p.Identity.Count > 0)
        {
            L.Add(C(d.CultureTitle, RX, ry2 + 4, RW, Amber));
            L.Add(B(RX, ry2 + 26, RW, 1, new Color(1f, 0.71f, 0.278f, 0.35f)));
            ry2 += 30f;
            for (var i = 0; i < p.Identity.Count && i < 5; i++)
            {
                if (ry2 + 40f > by - 166f) break;
                var r = p.Identity[i];
                var sc = r.Ok == true ? Green : r.Ok == false ? Red : Mute;
                var st = T(r.Ok == true ? d.Ui.Yes : r.Ok == false ? d.Ui.No : "?", RX, ry2 + 7, 50, 24, 11, sc, true, TextAnchor.MiddleCenter);
                st.style.letterSpacing = 1.2f * S;
                Border(st, sc);
                L.Add(st);
                L.Add(T(r.Text, RX + 62, ry2 + 2, RW - 62, 18, 11.5f, soft));
                L.Add(T(r.Note, RX + 62, ry2 + 19, RW - 62, 16, 10.5f, Soft));
                L.Add(B(RX, ry2 + 39, RW, 1, new Color(1f, 1f, 1f, 0.045f)));
                ry2 += 40f;
            }
            ry2 += 16f;
        }
        if (ry2 < by - 136f && (p.Price.Length > 0 || p.Money.Wage.Length > 0))
        {
            L.Add(C(d.Ui.Money, RX, ry2 + 4, RW, Amber));
            L.Add(B(RX, ry2 + 26, RW, 1, new Color(1f, 0.71f, 0.278f, 0.35f)));
            ry2 += 32f;
            if (p.Price.Length > 0)
            {
                L.Add(T(p.Price, RX, ry2, RW, 30, 24, p.PriceTone == "bad" ? Red : White, true));
                L.Add(T(p.Money.Budget, RX, ry2, RW, 30, 11, Soft, false, TextAnchor.MiddleRight));
                ry2 += 34f;
                if (p.Money.Share.HasValue)
                {
                    L.Add(B(RX, ry2, RW, 8, Track));
                    L.Add(B(RX, ry2, Math.Max(4f, RW * Math.Clamp(p.Money.Share.Value, 0f, 1f)), 8, p.PriceTone == "bad" ? Red : Green));
                    ry2 += 16f;
                }
            }
            if (p.Money.Wage.Length > 0) L.Add(T(p.Money.Wage, RX, ry2, RW, 22, 12.5f, Ink));
        }
        // Les deux choix du joueur (0.22.0), au-dessus des boutons de navigation : observer (il reste en tête de son
        // poste, marqué) ou rejeter (il sort de la liste tout de suite, et l'appli l'écarte de ses cibles).
        {
            var watched = RecruitChoices.Watched(p.Id);
            var wl = watched ? d.Ui.Unwatch : d.Ui.Watch;
            var ww = 36f + wl.Length * 8.6f;
            var wb = T(wl.ToUpperInvariant(), RX, by - 46, ww, 36, 12, watched ? Sky : Bg, true, TextAnchor.MiddleCenter, watched ? panel : Sky);
            wb.style.letterSpacing = 1.2f * S;
            wb.pickingMode = PickingMode.Position;
            if (watched) Border(wb, Sky);
            var pid = p.Id;
            wb.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ =>
            {
                RecruitChoices.ToggleWatch(pid);
                if (RecruitChoices.Watched(pid)) GameScout.Ask(pid, d.Ui); else GameScout.Clear();
                d.Trim(); Select(Math.Max(0, d.Players.FindIndex(z => z.Id == pid)));
            }));
            // Réponse des recruteurs du jeu : la question du jeu (avec son coût éventuel) puis oui ou non, ou le résultat.
            if (GameScout.For == pid && GameScout.State != GameScout.Step.Idle)
            {
                var st = GameScout.State;
                var col = st == GameScout.Step.Failed ? Red : st == GameScout.Step.Done ? Green : Sky;
                var confirm = st == GameScout.Step.Confirm;
                var sh = confirm ? 96f : 40f;
                var sy = by - 54f - sh;
                L.Add(B(RX, sy, RW, sh, panel));
                L.Add(B(RX, sy, 3, sh, col));
                var msg = T(GameScout.Text, RX + 12, sy + 4, RW - 20, confirm ? 56 : sh - 8, 10.5f, Ink, false, TextAnchor.UpperLeft);
                msg.style.whiteSpace = WhiteSpace.Normal;
                L.Add(msg);
                if (confirm)
                {
                    var yw = 30f + GameScout.Yes.Length * 8.6f;
                    var yb = T(GameScout.Yes.ToUpperInvariant(), RX + 12, sy + sh - 32, yw, 26, 11, Bg, true, TextAnchor.MiddleCenter, Sky);
                    yb.pickingMode = PickingMode.Position;
                    yb.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => GameScout.Confirm(d.Ui)));
                    L.Add(yb);
                    var nb = T(GameScout.No.ToUpperInvariant(), RX + 22 + yw, sy + sh - 32, 30f + GameScout.No.Length * 8.6f, 26, 11, Soft, true, TextAnchor.MiddleCenter, panel);
                    nb.pickingMode = PickingMode.Position;
                    Border(nb, Soft);
                    nb.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => GameScout.Clear()));
                    L.Add(nb);
                }
            }
            L.Add(wb);
            var rw = Math.Min(KR - RX - ww - 10f, 36f + d.Ui.Reject.Length * 8.6f);
            var rb = T(d.Ui.Reject.ToUpperInvariant(), RX + ww + 10f, by - 46, rw, 36, 12, Red, true, TextAnchor.MiddleCenter, panel);
            rb.style.letterSpacing = 1.2f * S;
            rb.pickingMode = PickingMode.Position;
            Border(rb, Red);
            rb.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { var at = _sel; RecruitChoices.Reject(pid); d.Players.RemoveAll(z => z.Id == pid); Select(Math.Min(at, Math.Max(0, d.Players.Count - 1))); }));
            L.Add(rb);
        }
        // Les deux boutons, en bas de la dernière colonne.
        var bx = RX;
        if (d.Players.Count > 1)
        {
            var nw = 36f + d.Ui.Next.Length * 8.6f;
            var next = T(d.Ui.Next.ToUpperInvariant(), bx, by, nw, 36, 12, Bg, true, TextAnchor.MiddleCenter, Amber);
            next.style.letterSpacing = 1.2f * S;
            next.pickingMode = PickingMode.Position;
            next.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => Select((_sel + 1) % Math.Max(1, d.Players.Count))));
            L.Add(next);
            bx += nw + 10f;
        }
        var gw = Math.Min(KR - bx, 36f + d.Ui.Game.Length * 8.6f);
        var game = T(d.Ui.Game.ToUpperInvariant(), bx, by, gw, 36, 12, Ink, true, TextAnchor.MiddleCenter, panel);
        game.style.letterSpacing = 1.2f * S;
        game.pickingMode = PickingMode.Position;
        Border(game, Mute);
        game.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _gameView = true; _scanAt = 0f; }));
        L.Add(game);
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

/// <summary>
/// Les choix du joueur sur l'écran Recrutement (0.22.0) : joueurs rejetés et joueurs à observer, gardés dans
/// « fmimmersion-recrutement-choix.json » du dossier du plugin. L'appli relit ce fichier et écarte les rejetés de ses
/// cibles ; rien n'est envoyé au jeu, sa propre sélection ne change pas.
/// </summary>
static class RecruitChoices
{
    const string FileName = "fmimmersion-recrutement-choix.json";
    static HashSet<string>? _rejected;
    static HashSet<string> _watch = new();

    sealed class Doc
    {
        public string Format { get; init; } = "";
        public List<string> Rejected { get; init; } = new();
        public List<string> Watch { get; init; } = new();
    }

    static void Load()
    {
        if (_rejected != null) return;
        _rejected = new HashSet<string>();
        try
        {
            var path = System.IO.Path.Combine(Plugin.DataDir, FileName);
            if (!System.IO.File.Exists(path)) return;
            var doc = System.Text.Json.JsonSerializer.Deserialize<Doc>(System.IO.File.ReadAllText(path), new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (doc == null || doc.Format != "fmi-recrutement-choix/1") return;
            _rejected = new HashSet<string>(doc.Rejected.Take(200));
            _watch = new HashSet<string>(doc.Watch.Take(200));
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Recrutement : choix illisibles ({e.GetType().Name} {e.Message})."); }
    }

    static void Save()
    {
        try
        {
            var path = System.IO.Path.Combine(Plugin.DataDir, FileName);
            var json = System.Text.Json.JsonSerializer.Serialize(new { format = "fmi-recrutement-choix/1", rejected = _rejected!.OrderBy(x => x).ToList(), watch = _watch.OrderBy(x => x).ToList() });
            var tmp = path + ".tmp";
            System.IO.File.WriteAllText(tmp, json, new System.Text.UTF8Encoding(false));
            System.IO.File.Move(tmp, path, true);
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Recrutement : choix non enregistrés ({e.GetType().Name} {e.Message})."); }
    }

    internal static bool Rejected(string id) { Load(); return _rejected!.Contains(id); }
    internal static bool Watched(string id) { Load(); return _watch.Contains(id); }
    internal static void Reject(string id) { Load(); if (id.Length == 0) return; _rejected!.Add(id); _watch.Remove(id); Save(); }
    internal static void ToggleWatch(string id) { Load(); if (id.Length == 0) return; if (!_watch.Remove(id)) _watch.Add(id); Save(); }

    /// <summary>Oublie les choix devenus inutiles : un rejeté que l'appli n'envoie plus est écarté chez elle aussi.</summary>
    internal static void Sync(HashSet<string> present)
    {
        Load();
        var n = _rejected!.RemoveWhere(x => !present.Contains(x)) + _watch.RemoveWhere(x => !present.Contains(x));
        if (n > 0) Save();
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
    /// <summary>Les besoins du onze, poste par poste (0.21.0).</summary>
    public RecruitNeeds? Needs { get; init; }
    public RecruitUi Ui { get; init; } = new();

    /// <summary>Bornes : la vue n'a pas d'ascenseur.</summary>
    internal void Trim()
    {
        if (Culture.Count > 8) Culture.RemoveRange(8, Culture.Count - 8);
        RecruitChoices.Sync(new HashSet<string>(Players.Select(p => p.Id)));
        Players.RemoveAll(p => RecruitChoices.Rejected(p.Id));
        if (Players.Count > 20) Players.RemoveRange(20, Players.Count - 20);
        if (Needs != null && Needs.Items.Count > 11) Needs.Items.RemoveRange(11, Needs.Items.Count - 11);
        // La liste se lit par poste, du gardien à l'avant-centre ; dans un poste, l'ordre de l'appli (le plus utile d'abord).
        var order = new Dictionary<string, float>();
        foreach (var p in Players)
            if (!order.ContainsKey(p.Pos))
                order[p.Pos] = p.Pitch != null && p.Pitch.At >= 0 && p.Pitch.At < p.Pitch.Slots.Count ? -p.Pitch.Slots[p.Pitch.At].Y * 1000f + p.Pitch.Slots[p.Pitch.At].X : 1e9f;
        var sorted = Players.OrderBy(p => order[p.Pos]).ThenBy(p => p.Pos, StringComparer.Ordinal).ThenBy(p => RecruitChoices.Watched(p.Id) ? 0 : 1).ToList();
        Players.Clear();
        Players.AddRange(sorted);
        foreach (var p in Players)
        {
            if (p.Identity.Count > 8) p.Identity.RemoveRange(8, p.Identity.Count - 8);
            if (p.Chips.Count > 8) p.Chips.RemoveRange(8, p.Chips.Count - 8);
            if (p.Duel != null && p.Duel.Rows.Count > 14) p.Duel.Rows.RemoveRange(14, p.Duel.Rows.Count - 14);
            if (p.Pitch != null && p.Pitch.Slots.Count > 11) p.Pitch.Slots.RemoveRange(11, p.Pitch.Slots.Count - 11);
        }
    }
}

sealed class RecruitNeeds
{
    public string Title { get; init; } = "";
    public string Lead { get; init; } = "";
    public string None { get; init; } = "";
    public List<RecruitNeed> Items { get; init; } = new();
}

sealed class RecruitNeed
{
    public string Pos { get; init; } = "";
    public string Name { get; init; } = "";
    public string Fit { get; init; } = "";
    public string Gap { get; init; } = "";
    public string Tone { get; init; } = "good";
    public int Prio { get; init; }
    public string Backup { get; init; } = "";
    public string BackupTone { get; init; } = "info";
    public RecruitNeedLead? Lead { get; init; }
}

sealed class RecruitNeedLead
{
    public string Id { get; init; } = "";
    public string Name { get; init; } = "";
    public string Gain { get; init; } = "";
    public string Tone { get; init; } = "info";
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
    /// <summary>« Est-ce un bon coup ? » (0.19.0) : niveau face au groupe, prix face au niveau, âge.</summary>
    public RecruitWorth? Worth { get; init; }
    /// <summary>La conclusion de l'adjoint : quoi faire de ce joueur, et pourquoi (0.20.0).</summary>
    public RecruitCall? Call { get; init; }
    /// <summary>Ses stats de match situées dans notre ligne (0.19.0).</summary>
    public RecruitStats? Data { get; init; }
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

sealed class RecruitStats
{
    public string Minutes { get; init; } = "";
    public List<RecruitStat> Rows { get; init; } = new();
}

sealed class RecruitStat
{
    public string Label { get; init; } = "";
    public string Value { get; init; } = "";
    public float? Rank { get; init; }
    public string Tone { get; init; } = "info";
}

sealed class RecruitCall
{
    public string Label { get; init; } = "";
    public string Tone { get; init; } = "info";
    public string Why { get; init; } = "";
}

sealed class RecruitWorth
{
    public string Verdict { get; init; } = "";
    public string Tone { get; init; } = "info";
    public string Fit { get; init; } = "";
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
    public string Worth { get; init; } = "Est-ce un bon coup ?";
    public string KLevel { get; init; } = "Niveau";
    public string KWorth { get; init; } = "Valeur";
    public string KTrust { get; init; } = "Fiabilité";
    public string KIdentity { get; init; } = "Identité";
    public string KProject { get; init; } = "Projet";
    public string Data { get; init; } = "Ses stats de match";
    public string Adjoint { get; init; } = "";
    public string Grade { get; init; } = "";
    public string Watch { get; init; } = "Observer";
    public string Unwatch { get; init; } = "Ne plus observer";
    public string Watched { get; init; } = "À observer";
    public string Reject { get; init; } = "Rejeter";
    public string ScoutReading { get; init; } = "Je demande aux recruteurs du jeu…";
    public string ScoutSent { get; init; } = "Demande envoyée : les recruteurs du jeu l'observent.";
    public string ScoutAlready { get; init; } = "Les recruteurs du jeu l'observent déjà.";
    public string ScoutNotListed { get; init; } = "Pas dans ta sélection du jeu : ajoute-le à ta sélection pour le faire observer.";
    public string ScoutUnavailable { get; init; } = "Le jeu ne propose pas de l'observer pour l'instant.";
    public string ScoutFailed { get; init; } = "La demande n'a pas pu partir. Rien n'a changé dans ta partie.";
}
