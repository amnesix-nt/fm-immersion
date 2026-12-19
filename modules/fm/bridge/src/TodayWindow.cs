extern alias UnityCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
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

    TodayData? _data;
    string _tab = "today";
    int _page;
    bool _stopped;
    int _errors;
    float _scanAt;
    // Notre page, posée DANS le Portail du jeu (voir Attach).
    readonly Dictionary<string, Texture2D?> _faces = new();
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
        try
        {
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
                if (_layer != null && !_game) Rebuild();
            }
            // Ni touche ni fenêtre : on s'installe dans le Portail du jeu, et on s'y réinstalle à chaque retour dessus.
            if (Time.unscaledTime > _scanAt) { _scanAt = Time.unscaledTime + 0.5f; Attach(); AttachSquad(); AttachScout(); Frame(); }
        }
        catch (Exception e) { Fail("image", e); }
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
        if (!game) Rebuild();
    }

    // ---------- « Ton onze » dans l'écran Effectif du jeu ----------

    // L'Effectif de FM27 est la même grille que le Portail ; la case « FirstTeamOverview » porte le tableau des joueurs.
    // On y pose en tête un bandeau à nous : les portraits des titulaires en grand (pack de visages) et, sous chacun, le
    // verdict de l'adjoint en quelques mots (bloc `squad` écrit par l'appli, 0.11.0). Le tableau du jeu est seulement
    // descendu de la hauteur du bandeau : rien n'est retiré ni envoyé au jeu.
    const float BandH = 264f;
    VisualElement? _sqCell, _sqBand, _sqGame;
    string _sqKey = "";

    void AttachSquad()
    {
        var sq = _data?.Squad;
        if (sq == null || sq.Players.Count == 0) { DetachSquad(); return; }
        var key = _data!.Key + "|" + string.Join("|", sq.Players.ConvertAll(x => x.Name + ":" + x.Line + ":" + x.Face));
        if (_sqBand != null && _sqBand.panel != null && _sqCell != null && _sqCell.panel != null && key == _sqKey) return;
        var root = GameUi.Root();
        var body = root == null ? null : GameUi.Child(root, "MenuBody");
        var screen = body != null && body.childCount > 0 ? body[0] : null;
        if (screen == null || screen.name != "SquadScreen") return;
        var grid = GameUi.Find(screen, "GridLayoutElementContent", 0);
        var cell = grid == null ? null : GameUi.Child(grid, "FirstTeamOverview");
        if (cell == null) return;
        VisualElement? game = null;
        for (var i = 0; i < cell.childCount && game == null; i++)
        {
            var c = cell[i];
            if (c != null && !(c.name ?? "").StartsWith("FMImmersion", StringComparison.Ordinal)) game = c;
        }
        if (game == null) return;

        DetachSquad();
        _sqCell = cell; _sqGame = game; _sqKey = key;
        // Le contenu du jeu occupe la case moins le bandeau, quelle que soit sa mise en page d'origine.
        game.style.position = Position.Absolute;
        game.style.left = 0; game.style.right = 0; game.style.bottom = 0;
        game.style.top = BandH;
        game.style.width = new StyleLength(StyleKeyword.Auto);
        game.style.height = new StyleLength(StyleKeyword.Auto);

        // Le bandeau « Direct TV » : la présentation des équipes d'une soirée de match. Le titre en très grand avec le
        // mot de l'adjoint, puis les onze portraits. (Le bandeau du prochain match est sur tous les écrans : Frame.)
        var band = new VisualElement { name = "FMImmersionOnze", pickingMode = PickingMode.Ignore };
        band.style.position = Position.Absolute;
        band.style.left = 0; band.style.right = 0; band.style.top = 0;
        band.style.height = BandH - 8f;
        band.style.backgroundColor = Direct.Black;
        band.style.borderTopWidth = 3; band.style.borderTopColor = Direct.BlueHi;
        band.style.overflow = Overflow.Hidden;
        band.style.paddingLeft = 14; band.style.paddingRight = 14; band.style.paddingTop = 8; band.style.paddingBottom = 8;

        var row = Affiche.Row();
        row.style.alignItems = Align.Stretch;
        row.style.flexGrow = 1; row.style.flexShrink = 1; row.style.flexBasis = 0;
        band.Add(row);

        var head = new VisualElement();
        head.style.width = 300; head.style.flexShrink = 0;
        head.style.paddingRight = 14;
        head.style.overflow = Overflow.Hidden;
        var (l1, l2) = Direct.TwoLines(sq.Title);
        var size = Math.Max(l1.Length, l2.Length) > 10 ? 50f : 62f;
        head.Add(Direct.T(l1, size, Direct.White));
        if (l2.Length > 0)
        {
            var t2 = Direct.T(l2, size, Affiche.Amber);
            t2.style.marginTop = -size * 0.2f;
            head.Add(t2);
        }
        var word = _data!.Brief.Items.Count > 0 ? _data.Brief.Items[0].Text : "";
        if (word.Length > 0)
        {
            var panel = Direct.WhitePanel(out var say);
            panel.style.marginTop = 6;
            panel.style.flexGrow = 1; panel.style.flexShrink = 1; panel.style.flexBasis = 0;
            say.Add(Direct.T(_data.Brief.Title, 15, Direct.Red));
            var q = Affiche.Text(word, 13, Direct.Ink, true);
            q.style.marginTop = 2;
            say.Add(q);
            head.Add(panel);
        }
        row.Add(head);

        foreach (var pl in sq.Players)
        {
            var card = Direct.Portrait(Face(pl.Face), Direct.Short(pl.Name), pl.Pos, pl.Line,
                pl.Tone == "info" ? Direct.White : Affiche.Tone(pl.Tone), pl.Num, false, 19f, Direct.Black);
            card.style.marginLeft = 2;
            row.Add(card);
        }
        cell.Add(band);
        _sqBand = band;
        Plugin.Log.LogInfo($"FM Immersion : « {sq.Title} » posé dans l'Effectif du jeu ({sq.Players.Count} joueurs).");
    }

    void DetachSquad()
    {
        if (_sqGame != null && _sqGame.panel != null)
        {
            var none = new StyleLength(StyleKeyword.Null);
            _sqGame.style.position = Position.Relative;
            _sqGame.style.left = none; _sqGame.style.right = none; _sqGame.style.top = none; _sqGame.style.bottom = none;
            _sqGame.style.width = none; _sqGame.style.height = none;
        }
        _sqBand?.RemoveFromHierarchy();
        _sqBand = null; _sqCell = null; _sqGame = null; _sqKey = "";
    }

    // ---------- « Le marché du coach » dans l'écran Recrutement du jeu ----------

    // Le repérage de FM Immersion (Mercato › Repérage : joueurs suivis, signaux de prix, de contrat, de progression) posé
    // en tête de la grande case « RecruitmentContentBlock » du Recrutement du jeu (bloc `scout`, appli 0.1.271) : mêmes
    // portraits que la compo, le signal du moment sous chaque nom. Le contenu du jeu est seulement descendu.
    VisualElement? _scCell, _scBand, _scGame;
    string _scKey = "";

    void AttachScout()
    {
        var sc = _data?.Scout;
        if (sc == null || sc.Players.Count == 0) { DetachScout(); return; }
        var key = _data!.Key + "|" + string.Join("|", sc.Players.ConvertAll(x => x.Name + ":" + x.Line + ":" + x.Face));
        if (_scBand != null && _scBand.panel != null && _scCell != null && _scCell.panel != null && key == _scKey) return;
        var root = GameUi.Root();
        var body = root == null ? null : GameUi.Child(root, "MenuBody");
        var screen = body != null && body.childCount > 0 ? body[0] : null;
        if (screen == null || screen.name != "RecruitmentScreen") return;
        var grid = GameUi.Find(screen, "GridLayoutElementContent", 0);
        var cell = grid == null ? null : GameUi.Child(grid, "RecruitmentContentBlock");
        if (cell == null) return;
        VisualElement? game = null;
        for (var i = 0; i < cell.childCount && game == null; i++)
        {
            var c = cell[i];
            if (c != null && !(c.name ?? "").StartsWith("FMImmersion", StringComparison.Ordinal)) game = c;
        }
        if (game == null) return;

        DetachScout();
        _scCell = cell; _scGame = game; _scKey = key;
        const float h = 236f;
        game.style.position = Position.Absolute;
        game.style.left = 0; game.style.right = 0; game.style.bottom = 0;
        game.style.top = h;
        game.style.width = new StyleLength(StyleKeyword.Auto);
        game.style.height = new StyleLength(StyleKeyword.Auto);

        var band = new VisualElement { name = "FMImmersionMarche", pickingMode = PickingMode.Ignore };
        band.style.position = Position.Absolute;
        band.style.left = 0; band.style.right = 0; band.style.top = 0;
        band.style.height = h - 8f;
        band.style.backgroundColor = Direct.Black;
        band.style.borderTopWidth = 3; band.style.borderTopColor = Direct.BlueHi;
        band.style.overflow = Overflow.Hidden;
        band.style.flexDirection = FlexDirection.Row;
        band.style.alignItems = Align.Stretch;
        band.style.paddingLeft = 14; band.style.paddingRight = 14; band.style.paddingTop = 8; band.style.paddingBottom = 8;

        var head = new VisualElement();
        head.style.width = 300; head.style.flexShrink = 0;
        head.style.paddingRight = 14;
        head.style.justifyContent = Justify.Center;
        head.style.overflow = Overflow.Hidden;
        var (l1, l2) = Direct.TwoLines(sc.Title);
        var size = Math.Max(l1.Length, l2.Length) > 10 ? 50f : 62f;
        head.Add(Direct.T(l1, size, Direct.White));
        if (l2.Length > 0)
        {
            var t2 = Direct.T(l2, size, Affiche.Amber);
            t2.style.marginTop = -size * 0.2f;
            head.Add(t2);
        }
        band.Add(head);

        foreach (var pl in sc.Players)
        {
            var card = Direct.Portrait(Face(pl.Face), Direct.Short(pl.Name), pl.Pos, pl.Line,
                pl.Tone == "info" ? Direct.White : Affiche.Tone(pl.Tone), 0, false, 19f, Direct.Black, pl.Sub);
            card.style.marginLeft = 2;
            // Jamais plus large qu'un portrait de la compo, même avec deux ou trois joueurs suivis.
            card.style.maxWidth = 190;
            band.Add(card);
        }
        cell.Add(band);
        _scBand = band;
        Plugin.Log.LogInfo($"FM Immersion : « {sc.Title} » posé dans le Recrutement du jeu ({sc.Players.Count} joueurs).");
    }

    void DetachScout()
    {
        if (_scGame != null && _scGame.panel != null)
        {
            var none = new StyleLength(StyleKeyword.Null);
            _scGame.style.position = Position.Relative;
            _scGame.style.left = none; _scGame.style.right = none; _scGame.style.top = none; _scGame.style.bottom = none;
            _scGame.style.width = none; _scGame.style.height = none;
        }
        _scBand?.RemoveFromHierarchy();
        _scBand = null; _scCell = null; _scGame = null; _scKey = "";
    }

    // ---------- le cadre « Direct TV » de tous les écrans ----------

    // Sur chaque écran du jeu (hors match) : en haut, sous les barres du jeu, le bandeau penché de l'antenne (l'écran
    // ouvert en rouge, notre club en blanc, le prochain match en bleu) ; en bas, le fil blanc des dépêches. Les deux
    // sont posés dans le document du jeu, au-dessus des écrans et sous ses fenêtres ; les écrans du jeu sont
    // seulement resserrés de leur hauteur (voir Squeeze). Rien n'est envoyé au jeu.
    const float StripH = 38f, TickerH = 30f;
    VisualElement? _strip, _ticker, _padBody, _padReport;
    string _frameKey = "";
    float _frameLogAt = -1f;

    void Frame()
    {
        var root = GameUi.Root();
        var body = root == null ? null : GameUi.Child(root, "MenuBody");
        var report = root == null ? null : GameUi.Child(root, "ReportBody");
        var live = root == null ? null : GameUi.Child(root, "MenuBodyMatch");
        var d = _data;
        var screen = body != null && body.childCount > 0 && body[0] != null ? body[0].name ?? "" : "";
        var on = Plugin.SkinInGame && SkinPalette.On && d != null && screen.Length > 0 && !(live != null && live.childCount > 0);
        if (!on) { Unframe(); return; }

        if (_frameLogAt > 0 && Time.unscaledTime > _frameLogAt)
        {
            _frameLogAt = -1f;
            var c = body![0].worldBound;
            Plugin.Log.LogInfo($"Skin Direct : cadre posé sur {screen}, écran du jeu en {c.y:0}+{c.height:0} dans {body.worldBound.y:0}+{body.worldBound.height:0}.");
        }
        Squeeze(body!);
        if (report != null) Squeeze(report);
        var label = ScreenLabel(root!, screen);
        var key = screen + "|" + label + "|" + d!.Key + "|" + (d.Match?.Headline ?? "") + "|" + d.Breaking.Items.Count + "|" + (d.Gazette?.Title ?? "");
        if (key == _frameKey && _strip != null && _strip.panel != null && _ticker != null && _ticker.panel != null) return;
        Unframe();
        _frameKey = key;
        _frameLogAt = Time.unscaledTime + 1.5f;

        _padBody = body; _padReport = report;
        var top = body.worldBound.y - root!.worldBound.y;
        var at = report != null ? root.IndexOf(report) + 1 : root.IndexOf(body) + 1;

        _strip = Affiche.Row();
        _strip.name = "FMImmersionAntenne";
        _strip.pickingMode = PickingMode.Ignore;
        _strip.style.position = Position.Absolute;
        _strip.style.left = 0; _strip.style.right = 0; _strip.style.top = top;
        _strip.style.height = StripH;
        _strip.style.backgroundColor = new Color(0f, 0f, 0f, 0.55f);
        _strip.style.borderBottomWidth = 1; _strip.style.borderBottomColor = Direct.Edge;
        _strip.style.paddingLeft = 22; _strip.style.paddingRight = 22;
        _strip.style.overflow = Overflow.Hidden;
        _strip.Add(AirBanner(d, label, 28f));
        var gap = new VisualElement { pickingMode = PickingMode.Ignore };
        gap.style.flexGrow = 1;
        _strip.Add(gap);
        if (d.Gazette != null && d.Gazette.Title.Length > 0)
        {
            var una = Direct.T(d.Gazette.Label + "  ·  " + d.Gazette.Title, 17, new Color(1f, 1f, 1f, 0.8f), true);
            una.pickingMode = PickingMode.Ignore;
            una.style.flexShrink = 1;
            una.style.overflow = Overflow.Hidden;
            _strip.Add(una);
        }
        root.Insert(Math.Min(at, root.childCount), _strip);

        _ticker = Affiche.Row();
        _ticker.name = "FMImmersionFil";
        _ticker.pickingMode = PickingMode.Ignore;
        _ticker.style.position = Position.Absolute;
        _ticker.style.left = 0; _ticker.style.right = 0; _ticker.style.bottom = 0;
        _ticker.style.height = TickerH;
        _ticker.style.alignItems = Align.Stretch;
        _ticker.style.backgroundColor = Direct.White;
        _ticker.style.overflow = Overflow.Hidden;
        FillTicker(_ticker, d, 18f);
        root.Insert(Math.Min(at + 1, root.childCount), _ticker);
    }

    // Une marge intérieure sur « MenuBody » ne déplace pas les écrans du jeu (essai en jeu du 19/12/2026 : l'écran reste
    // en 85+860, il est posé en absolu). On resserre donc chaque écran lui-même : en absolu, entre le bandeau et le fil.
    readonly List<VisualElement> _squeezed = new();

    void Squeeze(VisualElement zone)
    {
        var n = zone.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = zone[i];
            if (c == null || _squeezed.Contains(c)) continue;
            c.style.position = Position.Absolute;
            c.style.left = 0; c.style.right = 0;
            c.style.top = StripH; c.style.bottom = TickerH;
            c.style.width = new StyleLength(StyleKeyword.Auto);
            c.style.height = new StyleLength(StyleKeyword.Auto);
            _squeezed.Add(c);
        }
        // Les écrans fermés par le jeu sortent de la liste.
        _squeezed.RemoveAll(e => e == null || e.panel == null);
    }

    void Unframe()
    {
        if (_strip == null && _ticker == null && _padBody == null && _squeezed.Count == 0) return;
        var none = new StyleLength(StyleKeyword.Null);
        foreach (var c in _squeezed)
        {
            if (c == null || c.panel == null) continue;
            c.style.position = new StyleEnum<Position>(StyleKeyword.Null);
            c.style.left = none; c.style.right = none; c.style.top = none; c.style.bottom = none;
            c.style.width = none; c.style.height = none;
        }
        _squeezed.Clear();
        _strip?.RemoveFromHierarchy();
        _ticker?.RemoveFromHierarchy();
        _strip = null; _ticker = null; _padBody = null; _padReport = null; _frameKey = "";
    }

    /// <summary>Le nom de l'écran ouvert, dans la langue du jeu : le texte de son entrée dans le menu du jeu, s'il en a une.</summary>
    static string ScreenLabel(VisualElement root, string screen)
    {
        var button = screen.StartsWith("Portal", StringComparison.Ordinal) ? "PortalButton"
            : screen.StartsWith("Squad", StringComparison.Ordinal) ? "SquadButton"
            : screen.StartsWith("Recruitment", StringComparison.Ordinal) ? "RecruitmentButton"
            : screen.StartsWith("Club", StringComparison.Ordinal) ? "ClubButton" : "";
        if (button.Length == 0) return "";
        var title = GameUi.Child(root, "MenuTitle");
        var b = title == null ? null : GameUi.Find(title, button, 0);
        var t = b == null ? null : GameUi.Find(b, "text", 0);
        var text = t?.TryCast<TextElement>()?.text ?? "";
        return text.Length <= 24 ? text.Trim() : "";
    }

    /// <summary>Le bandeau de l'antenne : l'écran en rouge, notre club en blanc, le prochain match en bleu.</summary>
    static VisualElement AirBanner(TodayData d, string label, float h)
    {
        var parts = new List<(string, Color, Color)>();
        if (label.Length > 0) parts.Add((label, Direct.Red, Direct.White));
        var m = d.Match;
        if (m == null)
        {
            parts.Add((d.Heading, parts.Count == 0 ? Direct.Red : Direct.White, parts.Count == 0 ? Direct.White : Direct.Ink));
            if (d.Sub.Length > 0) parts.Add((d.Sub, Direct.Blue, Direct.White));
            return Direct.Banner(h, parts.ToArray());
        }
        var p = d.Poster;
        var sep = m.Headline.IndexOf(" – ", StringComparison.Ordinal);
        var top = p?.Top.Length > 0 ? p.Top : sep > 0 ? m.Headline[..sep] : m.Headline;
        var bottom = p?.Bottom.Length > 0 ? p.Bottom : sep > 0 ? m.Headline[(sep + 3)..] : "";
        var mineTop = p == null || p.Mine != "bottom";
        var us = mineTop ? top : bottom;
        var them = mineTop ? bottom : top;
        var rest = m.When.Length > 0 ? m.When : m.Tag;
        if (them.Length > 0) rest += "  ·  " + them;
        if (p != null) foreach (var c in p.Chips) rest += "  ·  " + c;
        if (parts.Count == 0) parts.Add((m.Tag, Direct.Red, Direct.White));
        if (us.Length > 0) parts.Add((us, Direct.White, Direct.Ink));
        parts.Add((rest, Direct.Blue, Direct.White));
        return Direct.Banner(h, parts.ToArray());
    }

    /// <summary>Le fil : pastille rouge, puis les titres des dépêches (et la une de la gazette) sur une ligne, en encre sur blanc.</summary>
    static void FillTicker(VisualElement tick, TodayData d, float size)
    {
        var lf = Direct.T(d.Ui.Wire, size, Direct.White);
        lf.style.backgroundColor = Direct.Red;
        lf.style.unityTextAlign = TextAnchor.MiddleCenter;
        lf.style.flexShrink = 0;
        Affiche.Pad(lf, 18, 0);
        tick.Add(lf);
        var titles = new List<string>();
        foreach (var n in d.Breaking.Items) titles.Add(n.Title);
        if (d.Gazette != null && d.Gazette.Title.Length > 0) titles.Add(d.Gazette.Label + " : " + d.Gazette.Title);
        foreach (var it in d.Brief.Items) titles.Add(it.Text);
        for (var i = 0; i < titles.Count; i++)
        {
            if (i > 0)
            {
                var dotSep = Direct.T("·", size, Direct.Red);
                dotSep.style.unityTextAlign = TextAnchor.MiddleCenter;
                dotSep.style.marginLeft = 20; dotSep.style.flexShrink = 0;
                tick.Add(dotSep);
            }
            var tt = Direct.T(titles[i], size, Direct.Ink);
            tt.style.unityTextAlign = TextAnchor.MiddleLeft;
            tt.style.marginLeft = 20; tt.style.flexShrink = 0;
            tick.Add(tt);
        }
    }

    // ---------- construction ----------

    void Rebuild()
    {
        try
        {
            if (_layer == null) return;
            _layer.Clear();
            var d = _data;
            // Notre barre, sous celles du jeu : les écrans de FM Immersion, le club et la date du relevé.
            var bar = Affiche.Row();
            bar.style.backgroundColor = Direct.Glass;
            bar.style.borderBottomWidth = 1; bar.style.borderBottomColor = Direct.Edge;
            bar.style.flexShrink = 0;
            bar.style.height = 42;
            Affiche.Pad(bar, 18, 0);
            if (d != null)
                foreach (var (id, label) in new[] { ("today", d.Ui.Tabs.Home), ("gazette", d.Ui.Tabs.Gazette), ("breaking", d.Ui.Tabs.Breaking) })
                    bar.Add(_tab == id
                        ? Direct.SkewButton(label, 28, Direct.White, Direct.Ink, () => Go(id), e => Fail("clic", e))
                        : Direct.TextButton(label, 19, new Color(1f, 1f, 1f, 0.7f), () => Go(id), e => Fail("clic", e)));
            var gap = new VisualElement();
            gap.style.flexGrow = 1;
            bar.Add(gap);
            if (d != null && d.Sub.Length > 0)
            {
                var sub = Direct.T(d.Sub, 17, new Color(1f, 1f, 1f, 0.8f));
                sub.style.marginRight = 18;
                bar.Add(sub);
            }
            bar.Add(Direct.TextButton(d?.Ui.GameView.Length > 0 ? d.Ui.GameView : "Vue du jeu", 17, new Color(1f, 1f, 1f, 0.7f), () => View(true), e => Fail("clic", e)));
            _layer.Add(bar);

            if (d == null)
            {
                var wait = Affiche.Text("Ouvre FM Immersion sur ton PC : il prépare ici ton jour de match, la gazette et les dépêches.", 18, Affiche.Text_);
                wait.style.marginLeft = 48; wait.style.marginTop = 48;
                _layer.Add(wait);
                return;
            }

            switch (_tab)
            {
                case "gazette": GazetteTab(Column(), d); break;
                case "breaking": BreakingTab(Column(), d); break;
                default: Home(d); break;
            }
        }
        catch (Exception e) { Fail("construction", e); }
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

        // L'affiche : le match en très grand à gauche, sous son bandeau penché ; le duel des deux hommes à droite.
        var hero = Affiche.Row();
        hero.style.alignItems = Align.Stretch;
        // Sans match ni duel, l'affiche se réduit à son texte et les cartes prennent la place.
        if (m != null || p?.Us != null || p?.Them != null) { hero.style.flexGrow = 1.35f; hero.style.flexShrink = 1; hero.style.flexBasis = 0; }
        else hero.style.flexShrink = 0;
        hero.style.paddingLeft = 22; hero.style.paddingRight = 18; hero.style.paddingTop = 16; hero.style.paddingBottom = 14;
        _layer!.Add(hero);

        var left = new VisualElement();
        left.style.flexGrow = 1.25f; left.style.flexShrink = 1; left.style.flexBasis = 0;
        left.style.paddingRight = 24;
        left.style.overflow = Overflow.Hidden;
        hero.Add(left);

        if (m != null)
        {
            // Notre club en ambre, l'adversaire en blanc, dans l'ordre domicile puis extérieur.
            var sep = m.Headline.IndexOf(" – ", StringComparison.Ordinal);
            var top = p?.Top.Length > 0 ? p.Top : sep > 0 ? m.Headline[..sep] : m.Headline;
            var bottom = p?.Bottom.Length > 0 ? p.Bottom : sep > 0 ? m.Headline[(sep + 3)..] : "";
            var mineTop = p != null && p.Mine == "top";
            var longest = Math.Max(top.Length, bottom.Length);
            var size = longest > 22 ? 64f : longest > 15 ? 84f : 108f;
            var t1 = Direct.T(top, size, mineTop ? Affiche.Amber : Direct.White);
            left.Add(t1);
            if (bottom.Length > 0)
            {
                var t2 = Direct.T(bottom, size, mineTop ? Direct.White : Affiche.Amber);
                t2.style.marginTop = -size * 0.2f;
                left.Add(t2);
            }
        }
        else
        {
            left.Add(Direct.Banner(34, (d.Heading, Direct.Red, Direct.White)));
            var t = Direct.T(d.Ui.MatchEmpty, 58, Direct.White);
            t.style.marginTop = 6; t.style.marginBottom = 10;
            t.style.whiteSpace = WhiteSpace.Normal;
            left.Add(t);
        }

        // L'adjoint en direct : panneau blanc au bord penché, trois lignes au plus.
        var adj = Direct.WhitePanel(out var word, 20f);
        adj.style.marginTop = 8;
        adj.style.flexShrink = 1;
        word.style.paddingLeft = 10; word.style.paddingTop = 10; word.style.paddingBottom = 12;
        word.Add(Direct.T(d.Brief.Title, 19, Direct.Red));
        if (d.Brief.Items.Count == 0)
        {
            var none = Affiche.Text(d.Brief.Empty, 16, Direct.Ink, true);
            none.style.marginTop = 4;
            word.Add(none);
        }
        var shown = 0;
        foreach (var it in d.Brief.Items)
        {
            if (shown++ >= 3) break;
            var row = Affiche.Row();
            row.style.alignItems = Align.FlexStart;
            row.style.marginTop = 5;
            var dot = Affiche.Dot(it.Tone);
            dot.style.backgroundColor = it.Tone == "bad" ? Direct.Red : it.Tone == "good" ? new Color(0.05f, 0.55f, 0.28f, 1f) : it.Tone == "warn" ? new Color(0.85f, 0.5f, 0f, 1f) : Direct.Blue;
            row.Add(dot);
            var t = Affiche.Text(it.Text, 16, Direct.Ink, true);
            t.style.flexShrink = 1;
            row.Add(t);
            word.Add(row);
        }
        left.Add(adj);

        if (p != null && (p.Us != null || p.Them != null))
        {
            var duel = Affiche.Row();
            duel.style.alignItems = Align.Stretch;
            duel.style.flexGrow = 1; duel.style.flexShrink = 1; duel.style.flexBasis = 0;
            hero.Add(duel);
            if (p.Us != null) duel.Add(Direct.Portrait(Face(p.Us.Face), p.Us.Name, p.Us.Label, p.Us.Line, Direct.White, 0, false, 26f, null));
            if (p.Them != null)
            {
                var c = Direct.Portrait(Face(p.Them.Face), p.Them.Name, p.Them.Label, p.Them.Line, Direct.White, 0, true, 26f, null);
                if (p.Us != null) c.style.marginLeft = 14;
                duel.Add(c);
            }
        }

        // Trois panneaux : la gazette, les dépêches, l'avant-match.
        var cards = Affiche.Row();
        cards.style.alignItems = Align.Stretch;
        cards.style.flexGrow = 1; cards.style.flexShrink = 1; cards.style.flexBasis = 0;
        cards.style.paddingLeft = 18; cards.style.paddingRight = 18; cards.style.paddingBottom = 12;
        _layer.Add(cards);

        var g = d.Gazette;
        var gcard = Direct.GlassCard(g?.Label ?? d.Ui.Tabs.Gazette, out var gc);
        gcard.style.marginRight = 14;
        if (g == null) gc.Add(Affiche.Text(d.Ui.GazetteEmpty, 15, Affiche.Soft));
        else
        {
            var gt = Direct.T(g.Title, g.Title.Length > 60 ? 28 : 36, Direct.White);
            gt.style.whiteSpace = WhiteSpace.Normal;
            gc.Add(gt);
            if (g.Lede.Length > 0) gc.Add(Spaced(Affiche.Text(g.Lede, 14, Affiche.Soft), 6));
            gc.Add(Spaced(Direct.SkewButton(d.Ui.Tabs.Gazette + " »", 28, Affiche.Amber, Direct.Ink, () => Go("gazette"), e => Fail("clic", e)), 10));
        }
        cards.Add(gcard);

        var bcard = Direct.GlassCard(d.Breaking.Title, out var bc);
        bcard.style.marginRight = 14;
        if (d.Breaking.Items.Count == 0) bc.Add(Affiche.Text(d.Breaking.Empty, 15, Affiche.Soft));
        var nb = 0;
        foreach (var n in d.Breaking.Items)
        {
            if (nb++ >= 3) break;
            var top = Affiche.Row();
            if (nb > 1) top.style.marginTop = 9;
            var tag = Direct.T(n.Tag, 15, n.Tone == "bad" ? Affiche.Red : n.Tone == "good" ? Affiche.Green : Affiche.Amber);
            tag.style.marginRight = 10;
            top.Add(tag);
            top.Add(Affiche.Text(n.Date, 12, Affiche.Soft));
            bc.Add(top);
            bc.Add(Affiche.Text(n.Title, 16, Direct.White, true));
        }
        if (d.Breaking.Items.Count > 0) bc.Add(Spaced(Direct.TextButton(d.Breaking.Title + " »", 17, new Color(1f, 1f, 1f, 0.7f), () => Go("breaking"), e => Fail("clic", e)), 8));
        cards.Add(bcard);

        var mcard = Direct.GlassCard(d.Ui.Tabs.Match, out var mc);
        if (m == null) mc.Add(Affiche.Text(d.Ui.MatchEmpty, 15, Affiche.Soft));
        else
        {
            foreach (var r in m.Rows)
            {
                var row = Affiche.Row();
                row.style.alignItems = Align.FlexStart;
                row.style.marginBottom = 6; row.style.paddingBottom = 5;
                row.style.borderBottomWidth = 1; row.style.borderBottomColor = Direct.Edge;
                var l = Affiche.Text(r.Label, 13, Affiche.Soft);
                l.style.width = new Length(38, LengthUnit.Percent);
                l.style.flexShrink = 0;
                row.Add(l);
                var v = Affiche.Text(r.Value, 14, Direct.White, true);
                v.style.flexShrink = 1;
                row.Add(v);
                mc.Add(row);
            }
            if (m.Threat.Length > 0)
            {
                var q = Affiche.Text("« " + m.Threat + " »", 14, Direct.White);
                q.style.unityFontStyleAndWeight = FontStyle.Italic;
                q.style.marginTop = 4; q.style.paddingLeft = 10;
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

    /// <summary>Image d'un visage, lue une fois par fichier (PNG ou JPG du PC du joueur, 4 Mo au plus).</summary>
    Texture2D? Face(string path)
    {
        if (path.Length == 0) return null;
        if (_faces.TryGetValue(path, out var known)) return known;
        Texture2D? tex = null;
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (Path.IsPathRooted(path) && (ext == ".png" || ext == ".jpg") && File.Exists(path) && new FileInfo(path).Length <= 4 * 1024 * 1024)
            {
                tex = new Texture2D(2, 2);
                if (ImageConversion.LoadImage(tex, File.ReadAllBytes(path))) tex.hideFlags = HideFlags.HideAndDontSave;
                else tex = null;
            }
        }
        catch (Exception e) { tex = null; Fail("visage", e); }
        _faces[path] = tex;
        return tex;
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
        if (_errors >= 20) { _stopped = true; Plugin.Log.LogError("Aujourd'hui : trop d'erreurs, panneau arrêté."); }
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
    public TodayUi Ui { get; init; } = new();

    const int MaxItems = 8, MaxOthers = 3, MaxStories = 6, MaxBreaking = 5, MaxRows = 8;
    static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    internal static TodayData? Parse(string text)
    {
        var d = JsonSerializer.Deserialize<TodayData>(text, Opts);
        if (d == null || (d.Format != "fmi-aujourdhui/1" && d.Format != "fmi-aujourdhui/2") || string.IsNullOrEmpty(d.Key)) return null;
        // Bornes : le panneau n'a pas d'ascenseur, il doit tenir à l'écran.
        Cap(d.Brief.Items, MaxItems);
        if (d.Gazette != null) { Cap(d.Gazette.Others, MaxOthers); Cap(d.Gazette.Stories, MaxStories); }
        Cap(d.Breaking.Items, MaxBreaking);
        if (d.Match != null) Cap(d.Match.Rows, MaxRows);
        if (d.Poster != null) Cap(d.Poster.Chips, 4);
        if (d.Squad != null) Cap(d.Squad.Players, 11);
        if (d.Scout != null) Cap(d.Scout.Players, 10);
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
}
