extern alias UnityCore;
using System;
using System.Collections.Generic;
using System.Text;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// « Le cadre » (0.14.0) : la barre du haut de FM27 redessinée par FM Immersion, pour tous les écrans.
//
// - Rien n'est remplacé ni simulé : nos libellés sont dessinés par-dessus les boutons du jeu (menu du club, bouton
//   pour avancer) et laissent passer la souris (PickingMode.Ignore). Le clic arrive donc au vrai bouton du jeu, juste
//   dessous : le menu et « Continuer » marchent exactement comme avant, sans clic simulé.
// - Le texte de chaque libellé est celui du bouton du jeu, relu à l'écran (langue du joueur, « Continuer » qui devient
//   « Jouer le match », etc.). Si un texte n'est pas lisible, le cadre n'est pas posé et la barre du jeu reste.
// - Le dégradé aux couleurs du club de la barre est masqué (fond presque noir) ; F9 le remet et retire le cadre.
// - Pas de cadre pendant un match ni sans club (le menu du club n'existe pas).
public class Cadre : MonoBehaviour
{
    public Cadre(IntPtr p) : base(p) { }

    static readonly Color BarBg = new(0.027f, 0.039f, 0.055f, 1f);     // #070A0E
    static readonly Color Rule = new(0.094f, 0.122f, 0.153f, 1f);      // #181F27
    static readonly Color Soft = new(0.553f, 0.592f, 0.639f, 1f);      // #8D97A3
    static readonly Color Amber = new(1f, 0.71f, 0.278f, 1f);          // #FFB547
    static readonly Color Night = new(0.043f, 0.059f, 0.078f, 1f);     // #0B0F14
    static readonly Color Clear = new(0f, 0f, 0f, 0f);

    static readonly string[] Buttons = { "PortalButton", "SquadButton", "ClubTacticsButton", "RecruitmentButton", "TrainingButton", "ClubButton" };

    VisualElement? _layer, _nav, _gradients, _group, _continue;
    string _sig = "";
    float _scanAt;
    bool _stopped, _logged, _refused;
    int _errors;

    void Update()
    {
        if (_stopped || Time.unscaledTime < _scanAt) return;
        _scanAt = Time.unscaledTime + 0.25f;
        var t0 = Meter.Start();
        try { Tick(); }
        catch (Exception e) { Detach(); Fail(e); }
        finally { Meter.Stop(t0); }
    }

    void Tick()
    {
        var root = GameUi.Root();
        if (!Skin.On || root == null) { Detach(); return; }
        var match = GameUi.Child(root, "MenuBodyMatch");
        var title = GameUi.Child(root, "MenuTitle");
        if (title == null || (match != null && match.childCount > 0)) { Detach(); return; }
        if (_nav == null || _nav.panel == null) { _nav = GameUi.Find(title, "MainNav", 0); _gradients = null; _group = null; _continue = null; }
        if (_nav == null || _nav.worldBound.height < 10f) { Detach(); return; }
        if (_group == null || _group.panel == null) _group = GameUi.Find(_nav, "ManagingClubButtons", 0);
        if (_continue == null || _continue.panel == null) _continue = GameUi.Find(_nav, "continue-button", 0);
        if (_group == null) { Detach(); return; }

        // Ce qu'on va dessiner : un libellé par bouton du menu, et le bouton pour avancer.
        var body = GameUi.Child(root, "MenuBody");
        var screen = body != null && body.childCount > 0 ? body[0].name ?? "" : "";
        var active = ActiveOf(screen);
        var nb = _nav.worldBound;
        var pieces = new List<(Rect R, string Text, int Kind)>();
        var sig = new StringBuilder(160);
        sig.Append(active).Append('|').Append((int)nb.width).Append('|');
        foreach (var name in Buttons)
        {
            var b = GameUi.Child(_group, name) ?? GameUi.Find(_group, name, 0);
            if (b == null || b.resolvedStyle.display == DisplayStyle.None) continue;
            var r = b.worldBound;
            if (r.width < 8f) continue;
            var text = TextOf(b);
            if (text.Length == 0) { Refuse("le texte du bouton " + name + " n'est pas lisible"); return; }
            pieces.Add((r, text.ToUpperInvariant(), name == active ? 1 : 0));
            sig.Append(name).Append((int)r.x).Append(',').Append((int)r.width).Append(text).Append(';');
        }
        if (pieces.Count < 3) { Refuse("menu du club introuvable"); return; }
        if (_continue != null && _continue.worldBound.width > 8f && _continue.resolvedStyle.display != DisplayStyle.None)
        {
            var text = TextOf(_continue);
            if (text.Length > 0)
            {
                var r = _continue.worldBound;
                pieces.Add((r, text.ToUpperInvariant() + "  ▸", 2));
                sig.Append("go").Append((int)r.x).Append(',').Append((int)r.width).Append(text);
            }
        }
        var s = sig.ToString();
        if (_layer != null && _layer.panel != null && s == _sig) return;

        Detach();
        _sig = s;
        // Fond de la barre : le dégradé du club est masqué, fond presque noir (remis par Detach).
        _gradients = GameUi.Child(_nav, "Gradients");
        if (_gradients != null) _gradients.style.display = DisplayStyle.None;
        _nav.style.backgroundColor = BarBg;

        var sample = GameUi.Find(_group, "text", 0);
        var rb = root.worldBound;
        var layer = new VisualElement { name = "FMImmersionCadre", pickingMode = PickingMode.Ignore };
        layer.style.position = Position.Absolute;
        layer.style.left = nb.x - rb.x; layer.style.top = nb.y - rb.y; layer.style.width = nb.width; layer.style.height = nb.height;
        layer.style.borderBottomWidth = 1; layer.style.borderBottomColor = Rule;
        foreach (var (r, text, kind) in pieces) layer.Add(Piece(r, nb, text, kind, sample));
        root.Insert(Math.Min(root.IndexOf(title) + 1, root.childCount), layer);
        _layer = layer;
        if (!_logged) Plugin.Log.LogInfo($"Le cadre : barre du haut posée ({pieces.Count} libellés, écran {screen}).");
        _logged = true;
    }

    // Un libellé opaque, à la place exacte du bouton du jeu, qui laisse passer la souris.
    static VisualElement Piece(Rect r, Rect nav, string text, int kind, VisualElement? font)
    {
        var box = new VisualElement { pickingMode = PickingMode.Ignore };
        box.style.position = Position.Absolute;
        box.style.left = r.x - nav.x; box.style.width = r.width;
        box.style.alignItems = Align.Center; box.style.justifyContent = Justify.Center;
        box.style.overflow = Overflow.Hidden;
        if (kind == 2)
        {
            box.style.top = r.y - nav.y; box.style.height = r.height;
            box.style.backgroundColor = Amber;
        }
        else
        {
            // Toute la hauteur de la barre : le trait ambre de l'écran en cours est au bord bas.
            box.style.top = 0; box.style.height = nav.height;
            box.style.backgroundColor = BarBg;
            box.style.borderBottomWidth = 3;
            box.style.borderBottomColor = kind == 1 ? Amber : Clear;
        }
        var l = new Label(text) { pickingMode = PickingMode.Ignore };
        l.style.fontSize = kind == 2 ? 12.5f : 13f;
        l.style.color = kind == 2 ? Night : kind == 1 ? Amber : Soft;
        l.style.unityFontStyleAndWeight = FontStyle.Bold;
        l.style.letterSpacing = 1.2f;
        l.style.whiteSpace = WhiteSpace.NoWrap;
        l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
        l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
        if (font != null)
        {
            try { l.style.unityFontDefinition = font.resolvedStyle.unityFontDefinition; } catch { }
        }
        box.Add(l);
        return box;
    }

    static string ActiveOf(string screen)
    {
        if (screen.StartsWith("Portal", StringComparison.Ordinal)) return "PortalButton";
        if (screen.StartsWith("Squad", StringComparison.Ordinal)) return "SquadButton";
        if (screen.StartsWith("Tactic", StringComparison.Ordinal)) return "ClubTacticsButton";
        if (screen.StartsWith("Recruit", StringComparison.Ordinal)) return "RecruitmentButton";
        if (screen.StartsWith("Training", StringComparison.Ordinal)) return "TrainingButton";
        if (screen.StartsWith("Club", StringComparison.Ordinal)) return "ClubButton";
        return "";
    }

    // Le texte affiché par un bouton du jeu : son premier élément de texte non vide.
    static string TextOf(VisualElement e, int depth = 0)
    {
        if (depth > 12) return "";
        var t = e.TryCast<TextElement>();
        if (t != null)
        {
            var s = t.text;
            if (!string.IsNullOrWhiteSpace(s) && s.Length <= 40) return s.Trim();
        }
        var n = e.childCount;
        for (var i = 0; i < n; i++)
        {
            var c = e[i];
            if (c == null) continue;
            var s = TextOf(c, depth + 1);
            if (s.Length > 0) return s;
        }
        return "";
    }

    void Refuse(string why)
    {
        Detach();
        if (_refused) return;
        _refused = true;
        Plugin.Log.LogInfo("Le cadre : non posé, " + why + " (la barre du jeu reste).");
    }

    void Detach()
    {
        if (_layer != null) { try { _layer.RemoveFromHierarchy(); } catch { } }
        _layer = null; _sig = "";
        try
        {
            if (_gradients != null && _gradients.panel != null) _gradients.style.display = DisplayStyle.Flex;
            if (_nav != null && _nav.panel != null) _nav.style.backgroundColor = Clear;
        }
        catch { }
        _gradients = null;
    }

    void Fail(Exception e)
    {
        _errors++;
        Plugin.Log.LogWarning($"Le cadre : erreur {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10) { _stopped = true; Plugin.Log.LogError("Le cadre : trop d'erreurs, arrêté, la barre du jeu reste."); }
    }
}
