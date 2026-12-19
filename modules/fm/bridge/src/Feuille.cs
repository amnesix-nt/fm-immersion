extern alias UnityCore;
using System;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// Skin « Feuille de match » de FM Immersion dans FM27 (0.8.0) : l'habillage commun de nos écrans posés par-dessus le
// jeu (F7 et conférence de presse). Même identité que l'appli depuis le 12/12/2026 : papier clair, encre bleu nuit,
// surligneur ambre, filets fins et tampons, pas de cartes arrondies. Création originale de FM Immersion : rien n'est
// repris d'un autre skin, et aucun fichier du jeu n'est modifié (ces écrans vivent dans notre propre panneau UI Toolkit).
internal static class Feuille
{
    internal static readonly Color Paper = new(0.957f, 0.945f, 0.918f, 1f);      // #F4F1EA
    internal static readonly Color PaperDeep = new(0.906f, 0.886f, 0.839f, 1f);  // #E7E2D6, bandeau et lignes paires
    internal static readonly Color Ink = new(0.059f, 0.106f, 0.176f, 1f);        // #0F1B2D bleu nuit
    internal static readonly Color InkSoft = new(0.337f, 0.376f, 0.478f, 1f);    // #56607A
    internal static readonly Color Amber = new(1f, 0.71f, 0.278f, 1f);           // #FFB547
    internal static readonly Color AmberDark = new(0.561f, 0.329f, 0f, 1f);      // #8F5400, ambre lisible sur papier
    internal static readonly Color Highlight = new(1f, 0.71f, 0.278f, 0.45f);    // coup de surligneur
    internal static readonly Color Hairline = new(0.059f, 0.106f, 0.176f, 0.18f);
    internal static readonly Color Red = new(0.851f, 0.235f, 0.235f, 1f);        // #D93C3C
    internal static readonly Color Green = new(0.18f, 0.62f, 0.357f, 1f);        // #2E9E5B
    internal static readonly Color Clear = new(0f, 0f, 0f, 0f);

    internal static Color Tone(string tone) => tone switch { "bad" => Red, "warn" => Amber, "good" => Green, _ => InkSoft };

    // ---------- blocs ----------

    /// <summary>La feuille elle-même : papier, filet d'encre, liseré ambre en tête.</summary>
    internal static VisualElement Sheet(float widthPercent, float minWidth)
    {
        var w = new VisualElement();
        w.style.width = new Length(widthPercent, LengthUnit.Percent);
        w.style.minWidth = minWidth;
        w.style.backgroundColor = Paper;
        Border(w, Ink, 1);
        w.style.borderTopWidth = 6;
        w.style.borderTopColor = Amber;
        Pad(w, 22, 16);
        return w;
    }

    internal static Label Text(string t, int size, Color c, bool bold = false)
    {
        var l = new Label(t);
        l.style.fontSize = size;
        l.style.color = c;
        l.style.whiteSpace = WhiteSpace.Normal;
        if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
        return l;
    }

    /// <summary>Titre de rubrique en petites capitales, souligné d'un filet.</summary>
    internal static Label Section(string t)
    {
        var l = Text(t.ToUpperInvariant(), 12, InkSoft, true);
        l.style.marginTop = 6;
        l.style.marginBottom = 8;
        l.style.paddingBottom = 3;
        l.style.borderBottomWidth = 1;
        l.style.borderBottomColor = Hairline;
        return l;
    }

    /// <summary>Texte passé au surligneur ambre (la chose à retenir).</summary>
    internal static Label Marked(string t, int size)
    {
        var l = Text(t, size, Ink, true);
        l.style.backgroundColor = Highlight;
        l.style.alignSelf = Align.FlexStart;
        Pad(l, 4, 1);
        return l;
    }

    /// <summary>Tampon : rubrique encadrée en capitales (« OFFICIEL », « INFIRMERIE »).</summary>
    internal static Label Stamp(string t, Color c)
    {
        var l = Text(t.ToUpperInvariant(), 11, c, true);
        Border(l, c, 2);
        Pad(l, 6, 1);
        l.style.alignSelf = Align.FlexStart;
        return l;
    }

    internal static VisualElement Rule(float thickness = 1, float gap = 10)
    {
        var r = new VisualElement();
        r.style.height = thickness;
        r.style.backgroundColor = thickness > 1 ? Ink : Hairline;
        r.style.marginTop = gap;
        r.style.marginBottom = gap;
        return r;
    }

    internal static VisualElement Row()
    {
        var r = new VisualElement();
        r.style.flexDirection = FlexDirection.Row;
        r.style.alignItems = Align.Center;
        return r;
    }

    /// <summary>Case de feuille de match cochée à la couleur du ton (bon, à surveiller, urgent).</summary>
    internal static VisualElement Box(string tone)
    {
        var b = new VisualElement();
        b.style.width = 11; b.style.height = 11; b.style.marginTop = 5; b.style.marginRight = 10; b.style.flexShrink = 0;
        Border(b, Ink, 1);
        b.style.backgroundColor = tone == "info" ? Clear : Tone(tone);
        return b;
    }

    // ---------- boutons ----------

    /// <summary>Bouton principal : ambre, texte bleu nuit (jamais de blanc sur l'ambre).</summary>
    internal static Button Primary(string t, Action click, Action<Exception> fail) => Btn(t, click, fail, Amber, Ink, Ink);

    /// <summary>Bouton discret : papier, filet d'encre.</summary>
    internal static Button Ghost(string t, Action click, Action<Exception> fail) => Btn(t, click, fail, Paper, Ink, Ink);

    static Button Btn(string t, Action click, Action<Exception> fail, Color bg, Color fg, Color edge)
    {
        var b = new Button { text = t };
        b.style.fontSize = 13;
        b.style.color = fg;
        b.style.backgroundColor = bg;
        b.style.unityTextAlign = TextAnchor.MiddleCenter;
        b.style.minHeight = 28;
        b.style.marginLeft = 0; b.style.marginRight = 0;
        Pad(b, 10, 3);
        Round(b, 0);
        Border(b, edge, 1);
        b.RegisterCallback<MouseEnterEvent>((EventCallback<MouseEnterEvent>)(_ => b.style.backgroundColor = Highlight));
        b.RegisterCallback<MouseLeaveEvent>((EventCallback<MouseLeaveEvent>)(_ => b.style.backgroundColor = bg));
        b.add_clicked((Il2CppSystem.Action)(() =>
        {
            try { click(); } catch (Exception e) { fail(e); }
        }));
        return b;
    }

    /// <summary>Onglet : texte seul, l'onglet ouvert en encre grasse souligné d'ambre.</summary>
    internal static Button Tab(string t, bool active, Action click, Action<Exception> fail)
    {
        var b = new Button { text = t };
        b.style.fontSize = 14;
        b.style.color = active ? Ink : InkSoft;
        if (active) b.style.unityFontStyleAndWeight = FontStyle.Bold;
        b.style.backgroundColor = Clear;
        b.style.marginLeft = 0; b.style.marginRight = 16;
        Pad(b, 0, 4);
        Round(b, 0);
        Border(b, Clear, 0);
        b.style.borderBottomWidth = 3;
        b.style.borderBottomColor = active ? Amber : Clear;
        b.add_clicked((Il2CppSystem.Action)(() =>
        {
            try { click(); } catch (Exception e) { fail(e); }
        }));
        return b;
    }

    // ---------- outils ----------

    internal static void Pad(VisualElement e, float h, float v) { e.style.paddingLeft = h; e.style.paddingRight = h; e.style.paddingTop = v; e.style.paddingBottom = v; }
    internal static void Round(VisualElement e, float r) { e.style.borderTopLeftRadius = r; e.style.borderTopRightRadius = r; e.style.borderBottomLeftRadius = r; e.style.borderBottomRightRadius = r; }
    internal static void Border(VisualElement e, Color c, float w)
    {
        e.style.borderLeftWidth = w; e.style.borderRightWidth = w; e.style.borderTopWidth = w; e.style.borderBottomWidth = w;
        e.style.borderLeftColor = c; e.style.borderRightColor = c; e.style.borderTopColor = c; e.style.borderBottomColor = c;
    }
}
