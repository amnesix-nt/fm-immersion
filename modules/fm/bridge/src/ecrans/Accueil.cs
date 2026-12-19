extern alias UnityCore;
using System;
using System.Linq;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// L'accueil en « scène » (0.15.0) : sur le Portail de FM27, le prochain match mis en scène (les deux hommes du match,
// les deux clubs en très grand, l'échéance en bannière, le mot de l'adjoint), ce qu'il faut trancher, les joueurs à
// surveiller, la gazette et la suite du calendrier. Même visuel que le Recrutement (validé le 19/12/2026).
//
// - Lecture seule, tout vient de fmimmersion-aujourdhui.json déjà écrit par FM Immersion (aucun bloc nouveau).
// - « Écran du jeu » rend le Portail d'origine (messages, calendrier du jeu) ; une pastille ambre ramène l'accueil.
//   Le choix est gardé tant que le jeu tourne. F9 retire tout.
public sealed class Accueil
{
    /// <summary>Retire la vue (rechargement à chaud, arrêt).</summary>
    public void Stop() { try { Detach(); DropPill(); } catch { } }

    static readonly Color Bg = new(0.027f, 0.043f, 0.063f, 1f);        // #070B10
    static readonly Color Head = new(0.063f, 0.086f, 0.114f, 1f);
    static readonly Color Rule = new(1f, 1f, 1f, 0.06f);
    static readonly Color Ink = new(0.9f, 0.92f, 0.94f, 1f);
    static readonly Color White = new(0.95f, 0.957f, 0.969f, 1f);
    static readonly Color Soft = new(0.553f, 0.592f, 0.639f, 1f);
    static readonly Color Mute = new(0.34f, 0.38f, 0.44f, 1f);
    static readonly Color Amber = new(1f, 0.71f, 0.278f, 1f);
    static readonly Color Red = new(0.878f, 0.322f, 0.322f, 1f);
    static readonly Color Clear = new(0f, 0f, 0f, 0f);

    VisualElement? _layer, _pill;
    TodayData? _shown;
    int _facesRev;
    float _w, _h, _scanAt, S = 1f;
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
        var d = TodayWindow.Current;
        var root = GameUi.Root();
        if (!Skin.On || root == null || d == null || d.Key.Length == 0) { Detach(); DropPill(); return; }
        var body = GameUi.Child(root, "MenuBody");
        var screen = body != null && body.childCount > 0 ? body[0] : null;
        var match = GameUi.Child(root, "MenuBodyMatch");
        var here = screen != null && screen.name == "PortalScreen" && (match == null || match.childCount == 0);
        if (!here) { Detach(); DropPill(); return; }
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
        var layer = new VisualElement { name = "FMImmersionAccueil", pickingMode = PickingMode.Position };
        layer.style.position = Position.Absolute;
        layer.style.left = bb.x - rb.x; layer.style.top = bb.y - rb.y; layer.style.width = bb.width; layer.style.height = bb.height;
        layer.style.backgroundColor = Bg;
        layer.style.overflow = Overflow.Hidden;
        Build(layer, d, bb.width, bb.height);
        root.Insert(Math.Min(root.IndexOf(body) + 1, root.childCount), layer);
        _layer = layer;
        if (!_logged) Plugin.Log.LogInfo($"Accueil : scène posée sur le Portail ({bb.width:0}×{bb.height:0}).");
        _logged = true;
    }

    VisualElement B(float x, float y, float w, float h, Color c) => Recrue.Box(x * S, y * S, w * S, h * S, c);

    Label T(string t, float x, float y, float w, float h, float size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, Color? fill = null)
        => Recrue.Txt(t, x * S, y * S, w * S, h * S, Math.Max(8, (int)Math.Round(size * S)), c, bold, align, fill);

    Label C(string t, float x, float y, float w, Color c)
    {
        var l = T(t.ToUpperInvariant(), x, y, w, 18, 11, c, true);
        l.style.letterSpacing = 2.2f * S;
        return l;
    }

    Label Wrap(string t, float x, float y, float w, float h, float size, Color c, bool italic = false)
    {
        var l = T(t, x, y, w, h, size, c, false, TextAnchor.UpperLeft);
        l.style.whiteSpace = WhiteSpace.Normal;
        if (italic) l.style.unityFontStyleAndWeight = FontStyle.Italic;
        return l;
    }

    VisualElement Face(string path, float x, float y, float size)
    {
        var f = B(x, y, size, size, Clear);
        var tex = Faces.Get(path);
        if (tex != null)
        {
            f.style.backgroundImage = new StyleBackground(tex);
            f.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
        }
        return f;
    }

    void Build(VisualElement L, TodayData d, float w, float h)
    {
        S = w / 2258f;
        var H = h / S;
        var club = Recrue.Tint(Vues.Data?.Recruit?.Tint ?? "");
        var po = d.Poster;
        var m = d.Match;

        // La scène : notre homme du match dans le halo du club, le leur dans un halo rouge.
        L.Add(Recrue.Img(B(-40, -160, 940, 880, Bg), Recrue.Glow(), club));
        // Un écran de moins à ouvrir : le onze est sur l'accueil, à droite de l'affiche (il prend la place du buteur d'en face).
        var xi = d.Squad != null && d.Squad.Players.Count > 0 ? d.Squad : null;
        var themFace = xi == null && po?.Them != null && po.Them.Face.Length > 0 && Faces.Get(po.Them.Face) != null;
        if (xi != null)
        {
            L.Add(C(xi.Title, 980, 60, 360, Amber));
            var i = 0;
            foreach (var p in xi.Players.Take(12))
            {
                var px = 980f + (i % 4) * 92f; var py = 88f + (i / 4) * 128f;
                L.Add(B(px, py, 80, 80, new Color(1f, 1f, 1f, 0.04f)));
                if (p.Face.Length > 0) L.Add(Face(p.Face, px, py, 80));
                L.Add(B(px, py + 80, 80, 3, Recrue.ToneCol(p.Tone)));
                var nm = p.Name.Trim(); var sp = nm.LastIndexOf(' ');
                L.Add(T(sp > 0 ? nm[(sp + 1)..] : nm, px - 4, py + 86, 88, 18, 11.5f, White, true, TextAnchor.MiddleCenter));
                L.Add(T(p.Pos, px - 4, py + 102, 88, 16, 10, Soft, false, TextAnchor.MiddleCenter));
                i++;
            }
        }
        if (themFace) L.Add(Recrue.Img(B(820, -40, 640, 620, Bg), Recrue.Glow(), new Color(0.75f, 0.2f, 0.2f, 0.6f)));
        var tag = T(((m?.Tag ?? d.Heading) + (d.Sub.Length > 0 ? "  ·  " + d.Sub : "")).ToUpperInvariant(), 40, 22, 1300, 18, 11, new Color(0.5f, 0.71f, 0.9f, 1f), true);
        tag.style.letterSpacing = 3f * S;
        L.Add(tag);
        if (po?.Us != null && po.Us.Face.Length > 0) L.Add(Face(po.Us.Face, 60, 40, 400));
        if (themFace) L.Add(Face(po!.Them!.Face, 1000, 90, 300));
        if (po != null)
        {
            var mineTop = po.Mine == "top";
            float Size(string s) => Math.Min(88f, (xi != null ? 570f : 900f) / Math.Max(1, s.Length) / 0.6f);
            L.Add(T(po.Top.ToUpperInvariant(), 380, 150, 940, 96, Size(po.Top), mineTop ? White : new Color(0.82f, 0.84f, 0.87f, 0.85f), true));
            L.Add(T(po.Bottom.ToUpperInvariant(), 380, 240, 940, 96, Size(po.Bottom), mineTop ? new Color(0.82f, 0.84f, 0.87f, 0.85f) : White, true));
            L.Add(B(384, 150 + (mineTop ? 0 : 90) + 14, 6, 68, Amber));
            if (po.Us != null) { L.Add(T(po.Us.Name, 60, 446, 400, 22, 15, White, true, TextAnchor.MiddleCenter)); L.Add(T(po.Us.Line, 60, 468, 400, 18, 11.5f, Soft, false, TextAnchor.MiddleCenter)); }
            if (po.Them != null && themFace) { L.Add(T(po.Them.Name, 1000, 396, 300, 22, 14, White, true, TextAnchor.MiddleCenter)); L.Add(T(po.Them.Line, 1000, 418, 300, 18, 11.5f, Soft, false, TextAnchor.MiddleCenter)); }
            else if (po.Them != null && xi == null)
            {
                // Pas de visage en face : son nom, en clair, à côté du titre.
                L.Add(B(1000, 196, 3, 44, new Color(0.878f, 0.322f, 0.322f, 1f)));
                L.Add(T(po.Them.Name, 1016, 194, 330, 26, 17, White, true));
                L.Add(T(po.Them.Line, 1016, 220, 330, 20, 12, Soft));
            }
            var cx = 500f;
            foreach (var chip in po.Chips)
            {
                var cw = 24f + chip.Length * 6.8f;
                if (cx + cw > 960f) break;
                var c = T(chip, cx, 350, cw, 24, 11.5f, Ink, false, TextAnchor.MiddleCenter, new Color(0.027f, 0.043f, 0.063f, 0.7f));
                Recrue.Border(c, new Color(0.165f, 0.212f, 0.267f, 1f));
                L.Add(c);
                cx += cw + 8f;
            }
        }
        else if (m != null) L.Add(T(m.Headline.ToUpperInvariant(), 60, 180, 1260, 96, Math.Min(80f, 1200f / Math.Max(1, m.Headline.Length) / 0.6f), White, true));
        if (m != null)
        {
            L.Add(Recrue.Img(B(26, 500, 900, 62, Bg), Recrue.Banner(), Amber));
            var when = T((m.When + (m.Headline.Length > 0 ? "  ·  " + m.Headline : "")).ToUpperInvariant(), 62, 500, 820, 62, 30, Bg, true);
            when.style.letterSpacing = 1f * S;
            L.Add(when);
            if (m.Threat.Length > 0) L.Add(Wrap("« " + m.Threat + " »", 40, 578, 1260, 50, 16, Ink, true));
            var rx = 40f;
            foreach (var r in m.Rows.Take(6))
            {
                var rw = Math.Max(150f, 24f + Math.Max(r.Label.Length, r.Value.Length) * 7.4f);
                if (rx + rw > 1340f) break;
                L.Add(C(r.Label, rx, 640, rw, Mute));
                L.Add(T(r.Value, rx, 658, rw - 10, 22, 13, White, true));
                rx += rw;
            }
        }
        // Boutons : l'écran du jeu (les messages sont là).
        var gw = 40f + d.Ui.GameView.Length * 9f;
        var game = T(d.Ui.GameView.ToUpperInvariant(), 40, Math.Min(H - 54f, 830f), gw, 36, 12.5f, Bg, true, TextAnchor.MiddleCenter, Amber);
        game.style.letterSpacing = 1.4f * S;
        game.pickingMode = PickingMode.Position;
        game.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _gameView = true; _scanAt = 0f; }));
        L.Add(game);

        // La gazette, sous le match.
        var g = d.Gazette;
        if (g != null && g.Title.Length > 0)
        {
            var gy = 700f;
            L.Add(B(40, gy - 8, 1300, 1, Rule));
            L.Add(C(g.Label, 40, gy, 400, Amber));
            L.Add(T(g.Title, 40, gy + 20, 1300, 30, 21, White, true));
            L.Add(Wrap(g.Lede, 40, gy + 52, 1300, 52, 12.5f, Soft));
        }

        // À trancher : le mot de l'adjoint.
        const float MX = 1400f, MW = 400f;
        L.Add(B(MX - 30, 0, 1, H, Rule));
        L.Add(C(d.Brief.Title, MX, 22, MW, Amber));
        var y = 50f;
        if (d.Brief.Items.Count == 0) { L.Add(Wrap(d.Brief.Empty, MX, y, MW, 40, 12.5f, Soft)); y += 44f; }
        foreach (var it in d.Brief.Items.Take(6))
        {
            L.Add(B(MX, y + 2, 3, 40, Recrue.ToneCol(it.Tone)));
            L.Add(Wrap(it.Text, MX + 14, y, MW - 14, 44, 12.5f, Ink));
            y += 52f;
        }
        // À surveiller : les joueurs que la ligne de jours signale.
        var t = d.Temps;
        if (t != null)
        {
            var watch = t.Players.Where(p => p.Note.Length > 0).Take(Math.Max(0, (int)((H - y - 60f) / 46f))).ToList();
            if (watch.Count > 0)
            {
                y += 10f;
                L.Add(C(t.Ui.Xi.Length > 0 ? t.Ui.Decide : t.Ui.Decide, MX, y, MW, Amber));
                y += 28f;
                foreach (var p in watch)
                {
                    L.Add(Face(p.Face, MX, y, 38));
                    L.Add(T(p.Name, MX + 50, y, MW - 50, 20, 13, White, true));
                    L.Add(T(p.Note, MX + 50, y + 20, MW - 50, 18, 11.5f, Recrue.ToneCol(p.Tone)));
                    y += 46f;
                }
            }
        }

        // Les dépêches, sous les joueurs à surveiller : la place vide sert.
        var newsMid = d.Breaking.Items.Count > 0 && y < H - 120f;
        if (newsMid)
        {
            y += 16f;
            L.Add(C(d.Breaking.Title, MX, y, MW, Amber));
            y += 26f;
            foreach (var n in d.Breaking.Items.Take(Math.Max(1, (int)((H - y - 10f) / 50f))))
            {
                L.Add(B(MX, y + 2, 3, 40, Recrue.ToneCol(n.Tone)));
                L.Add(T(n.Title, MX + 14, y, MW - 14, 22, 13, White, true));
                L.Add(T(n.Body, MX + 14, y + 22, MW - 14, 18, 11.5f, Soft));
                y += 50f;
            }
        }

        // La suite : les prochains matchs, puis l'argent, le classement, les échéances.
        var RX = 1850f; var RW = 2258f - 24f - RX;
        L.Add(B(RX - 30, 0, 1, H, Rule));
        var ry = 22f;
        if (t != null)
        {
            // Les derniers résultats, puis la suite : plus besoin d'ouvrir le calendrier.
            var past = t.Matches.Where(x => x.Day < t.Today).OrderByDescending(x => x.Day).Take(3).ToList();
            if (past.Count > 0 && t.Ui.Past.Length > 0)
            {
                L.Add(C(t.Ui.Past, RX, ry, RW, Amber));
                ry += 26f;
                foreach (var mt in past)
                {
                    L.Add(B(RX, ry + 2, 3, 22, Recrue.ToneCol(mt.Tone)));
                    L.Add(T(mt.Title, RX + 14, ry, RW - 110, 24, 13.5f, White, true));
                    var dl = mt.Day < t.DayLabels.Count ? t.DayLabels[mt.Day] : "";
                    L.Add(T(dl, RX + RW - 100, ry, 100, 24, 12, Soft, false, TextAnchor.MiddleRight));
                    ry += 30f;
                }
                ry += 10f;
            }
            L.Add(C(t.Ui.Future, RX, ry, RW, Amber));
            ry += 28f;
            foreach (var mt in t.Matches.Where(x => x.Day >= t.Today).Take(4))
            {
                L.Add(B(RX, ry + 2, 3, 36, mt.Day == t.Today ? Amber : Mute));
                L.Add(T(mt.Title, RX + 14, ry, RW - 110, 22, 14, White, true));
                L.Add(T(mt.Sub, RX + 14, ry + 21, RW - 110, 18, 11.5f, Soft));
                var dl = mt.Day < t.DayLabels.Count ? t.DayLabels[mt.Day] : "";
                L.Add(T(dl, RX + RW - 100, ry, 100, 40, 13, mt.Day == t.Today ? Amber : Soft, true, TextAnchor.MiddleRight));
                ry += 46f;
            }
            ry += 10f;
            foreach (var lane in t.Lanes.Take(3))
            {
                if (lane.Items.Count == 0 || ry > H - 70f) continue;
                L.Add(C(lane.Label, RX, ry, RW, Amber));
                ry += 24f;
                foreach (var it in lane.Items.Take(2))
                {
                    L.Add(B(RX, ry + 2, 3, 34, Recrue.ToneCol(it.Tone)));
                    L.Add(Wrap(it.Text, RX + 14, ry, RW - 14, 38, 12, Ink));
                    ry += 44f;
                }
                ry += 6f;
            }
        }
        // Le recrutement en trois lignes : les joueurs suivis les mieux notés, sans ouvrir l'écran.
        var rec = Vues.Data?.Recruit;
        if (rec != null && rec.Players.Count > 0 && ry < H - 110f)
        {
            L.Add(C(rec.Title, RX, ry, RW, Amber));
            ry += 26f;
            foreach (var q in rec.Players.Take(Math.Max(1, Math.Min(5, (int)((H - ry - 10f) / 44f)))))
            {
                var qc = Recrue.ToneCol(q.Tone);
                L.Add(B(RX, ry + 2, 3, 36, qc));
                if (q.Face.Length > 0) L.Add(Face(q.Face, RX + 12, ry + 2, 36));
                L.Add(T(q.Name, RX + 58, ry, RW - 110, 20, 13, White, true));
                L.Add(T(q.Verdict + (q.Pos.Length > 0 ? " · " + q.Pos : ""), RX + 58, ry + 20, RW - 110, 18, 11.5f, qc));
                if (q.Grade.Length > 0) L.Add(T(q.Grade, RX + RW - 44, ry, 40, 40, 24, qc, true, TextAnchor.MiddleCenter));
                ry += 44f;
            }
            ry += 8f;
        }
        if (!newsMid && d.Breaking.Items.Count > 0 && ry < H - 130f)
        {
            L.Add(C(d.Breaking.Title, RX, ry, RW, Amber));
            ry += 28f;
            foreach (var n in d.Breaking.Items.Take(Math.Max(1, Math.Min(5, (int)((H - ry - 40f) / 52f)))))
            {
                L.Add(B(RX, ry + 2, 3, 40, Recrue.ToneCol(n.Tone)));
                L.Add(T(n.Title, RX + 14, ry, RW - 14, 22, 13, White, true));
                L.Add(T(n.Body, RX + 14, ry + 22, RW - 14, 18, 11.5f, Soft));
                ry += 52f;
            }
        }
    }

    void Pill(VisualElement root, VisualElement body, TodayData d)
    {
        if (_pill != null && _pill.panel != null) return;
        DropPill();
        var label = d.Ui.Tabs.Home.Length > 0 ? d.Ui.Tabs.Home : d.Heading;
        var p = Recrue.Txt(label.ToUpperInvariant(), 0, 0, 30f + label.Length * 8.6f, 28, 12, Bg, true, TextAnchor.MiddleCenter, Amber);
        p.name = "FMImmersionAccueilRetour";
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
        Plugin.Log.LogWarning($"Accueil : erreur {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10) { _stopped = true; Plugin.Log.LogError("Accueil : trop d'erreurs, vue arrêtée, le jeu reste d'origine."); }
    }
}
