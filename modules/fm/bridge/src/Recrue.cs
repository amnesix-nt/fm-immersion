extern alias UnityCore;
using System;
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
public class Recrue : MonoBehaviour
{
    public Recrue(IntPtr p) : base(p) { }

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

    const float HeadH = 40f, ColsH = 22f, RowH = 42f, SideW = 330f;

    VisualElement? _layer, _pill;
    RecruitData? _shown;
    int _facesRev;
    float _w, _h, _scanAt;
    bool _gameView, _stopped, _logged;
    int _errors;

    void Update()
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
        var d = TodayWindow.Current?.Recruit;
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

    void Build(VisualElement L, RecruitData d, float w, float h)
    {
        // En-tête : titre, phrase, bouton vers l'écran du jeu.
        L.Add(Box(0, 0, w, HeadH, Head));
        L.Add(Box(0, HeadH - 1, w, 1, Rule));
        var title = Txt(d.Title.ToUpperInvariant(), 14, 0, 420, HeadH, 15, Amber, true);
        title.style.letterSpacing = 1.5f;
        L.Add(title);
        L.Add(Txt(d.Lead, 440, 0, w - 440 - 200, HeadH, 12, Soft));
        var bw = 30f + d.Ui.Game.Length * 7.2f;
        var game = Txt(d.Ui.Game, w - bw - 14, 8, bw, HeadH - 16, 12, Ink, false, TextAnchor.MiddleCenter);
        game.pickingMode = PickingMode.Position;
        Border(game, Dim);
        game.RegisterCallback<PointerDownEvent>((EventCallback<PointerDownEvent>)(_ => { _gameView = true; _scanAt = 0f; }));
        L.Add(game);

        // À droite : l'identité du club, lignes numérotées (les numéros sont repris dans le tableau).
        var sx = w - SideW;
        L.Add(Box(sx, HeadH, 1, h - HeadH, Rule));
        L.Add(Cap(d.CultureTitle, sx + 14, HeadH + 8, SideW - 28, 18, Amber));
        var cy = HeadH + 32f;
        for (var i = 0; i < d.Culture.Count; i++)
        {
            L.Add(Txt((i + 1).ToString(), sx + 14, cy, 18, 18, 11, Bg, true, TextAnchor.MiddleCenter, Amber));
            var line = Txt(d.Culture[i], sx + 40, cy - 2, SideW - 54, 36, 12, Ink, false, TextAnchor.UpperLeft);
            line.style.whiteSpace = WhiteSpace.Normal;
            L.Add(line);
            cy += 40f;
        }

        // Le tableau.
        var tw = sx;
        var rules = Math.Min(d.Culture.Count, 6);
        const float xFace = 12f, xName = 52f, xVerdict = 270f, xGrade = 372f, xLine = 412f;
        var xPrice = tw - 190f;
        var xId = xPrice - 14f - rules * 24f;
        var y = HeadH;
        L.Add(Box(0, y + ColsH - 1, tw, 1, Rule));
        L.Add(Cap(d.Ui.Fits, xVerdict, y, 300, ColsH, Dim));
        if (rules > 0)
        {
            L.Add(Cap(d.Ui.Identity, xId - 140, y, 132, ColsH, Dim, TextAnchor.MiddleRight));
            for (var i = 0; i < rules; i++) L.Add(Txt((i + 1).ToString(), xId + i * 24, y, 18, ColsH, 10, Dim, true, TextAnchor.MiddleCenter));
        }
        L.Add(Cap(d.Ui.Price, xPrice, y, 176, ColsH, Dim, TextAnchor.MiddleRight));
        y += ColsH;
        var max = Math.Max(1, (int)((h - y) / RowH));
        for (var k = 0; k < d.Players.Count && k < max; k++)
        {
            var p = d.Players[k];
            if (k % 2 == 1) L.Add(Box(0, y, tw, RowH, BgAlt));
            var tone = p.Tone switch { "good" => Green, "warn" => Amber, "bad" => Red, _ => Blue };
            L.Add(Box(0, y + 4, 3, RowH - 8, tone));
            var face = Box(xFace, y + 5, RowH - 10, RowH - 10, Head);
            var tex = Faces.Get(p.Face);
            if (tex != null)
            {
                face.style.backgroundImage = new StyleBackground(tex);
                face.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            }
            L.Add(face);
            L.Add(Txt(p.Name, xName, y + 4, xVerdict - xName - 8, 18, 13, White, true));
            L.Add(Txt(p.Sub, xName, y + 22, xVerdict - xName - 8, 16, 11, Soft));
            L.Add(Txt(p.Verdict.ToUpperInvariant(), xVerdict, y + 5, 96, 16, 10, tone, true));
            if (p.Pos.Length > 0) L.Add(Txt(p.Pos, xVerdict, y + 22, 96, 16, 11, Soft));
            if (p.Grade.Length > 0)
            {
                var gc = p.Grade switch { "A" => Green, "B" => Green, "C" => Amber, _ => Red };
                L.Add(Txt(p.Grade, xGrade, y + 9, 24, 24, 14, Bg, true, TextAnchor.MiddleCenter, gc));
            }
            var lw = (rules > 0 ? xId - 150 : xPrice) - xLine - 10;
            L.Add(Txt(p.Line, xLine, y + 4, lw, 18, 12, Ink));
            if (p.Parts.Length > 0) L.Add(Txt(p.Parts, xLine, y + 22, lw, 16, 11, Dim));
            for (var i = 0; i < rules && i < p.Identity.Count; i++)
            {
                var ok = p.Identity[i].Ok;
                var mark = Box(xId + i * 24 + 4, y + RowH / 2f - 5, 10, 10, ok == true ? Green : ok == false ? Red : Bg);
                if (ok == null) Border(mark, Dim);
                L.Add(mark);
            }
            if (p.Price.Length > 0) L.Add(Txt(p.Price, xPrice, y, 176, RowH, 12, p.PriceTone == "bad" ? Red : Ink, p.PriceTone == "bad", TextAnchor.MiddleRight));
            y += RowH;
        }
    }

    static VisualElement Box(float x, float y, float w, float h, Color c)
    {
        var b = new VisualElement { pickingMode = PickingMode.Ignore };
        b.style.position = Position.Absolute;
        b.style.left = x; b.style.top = y; b.style.width = w; b.style.height = h;
        b.style.backgroundColor = c;
        return b;
    }

    static Label Txt(string t, float x, float y, float w, float h, int size, Color c, bool bold = false, TextAnchor align = TextAnchor.MiddleLeft, Color? fill = null)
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

    static Label Cap(string t, float x, float y, float w, float h, Color c, TextAnchor align = TextAnchor.MiddleLeft)
    {
        var l = Txt(t.ToUpperInvariant(), x, y, w, h, 10, c, true, align);
        l.style.letterSpacing = 1.5f;
        return l;
    }

    static void Border(VisualElement e, Color c)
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
    public List<RecruitPlayer> Players { get; init; } = new();
    public RecruitUi Ui { get; init; } = new();

    /// <summary>Bornes : la vue n'a pas d'ascenseur.</summary>
    internal void Trim()
    {
        if (Culture.Count > 8) Culture.RemoveRange(8, Culture.Count - 8);
        if (Players.Count > 20) Players.RemoveRange(20, Players.Count - 20);
        foreach (var p in Players) if (p.Identity.Count > 8) p.Identity.RemoveRange(8, p.Identity.Count - 8);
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
}

sealed class RecruitRule
{
    public string Text { get; init; } = "";
    public bool? Ok { get; init; }
}

sealed class RecruitUi
{
    public string Fits { get; init; } = "";
    public string Identity { get; init; } = "";
    public string Price { get; init; } = "";
    public string Game { get; init; } = "";
    public string Back { get; init; } = "";
    public string Empty { get; init; } = "";
}
