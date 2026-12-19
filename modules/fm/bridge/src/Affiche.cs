extern alias UnityCore;
using System;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.UIElements;

namespace Archivix;

// Skin « Jour de match » de FM Immersion dans FM27 (0.10.0) : l'habillage de l'accueil plein écran (F7). Fond bleu
// nuit, grands titres, ambre pour notre club, rouge pour l'adversaire, visages en grand. Création originale de
// FM Immersion : rien n'est repris d'un autre skin, aucun fichier du jeu n'est modifié. La conférence de presse garde
// la feuille de papier (Feuille.cs).
internal static class Affiche
{
    internal static readonly Color Night = new(0.043f, 0.078f, 0.133f, 1f);      // #0B1422 fond
    internal static readonly Color Panel = new(0.067f, 0.118f, 0.2f, 1f);        // #111E33 cartes
    internal static readonly Color PanelHi = new(0.102f, 0.169f, 0.278f, 1f);    // #1A2B47 survol, cases
    internal static readonly Color Bar = new(0.027f, 0.051f, 0.094f, 1f);        // #070D18 barres haut et bas
    internal static readonly Color Text_ = new(0.933f, 0.949f, 0.973f, 1f);      // #EEF2F8
    internal static readonly Color Soft = new(0.576f, 0.631f, 0.733f, 1f);       // #93A1BB
    internal static readonly Color Amber = new(1f, 0.71f, 0.278f, 1f);           // #FFB547
    internal static readonly Color Line = new(1f, 1f, 1f, 0.09f);
    internal static readonly Color Red = new(1f, 0.36f, 0.36f, 1f);              // #FF5C5C
    internal static readonly Color RedDeep = new(0.227f, 0.09f, 0.125f, 1f);     // #3A1720 panneau adverse
    internal static readonly Color Green = new(0.239f, 0.863f, 0.518f, 1f);      // #3DDC84
    internal static readonly Color Clear = new(0f, 0f, 0f, 0f);

    // Police des titres du jeu (celle de son menu principal), relevée quand on s'installe dans son interface.
    internal static VisualElement? FontSource;

    internal static Color Tone(string tone) => tone switch { "bad" => Red, "warn" => Amber, "good" => Green, _ => Soft };

    internal static Label Text(string t, int size, Color c, bool bold = false)
    {
        var l = new Label(t);
        l.style.fontSize = size;
        l.style.color = c;
        l.style.whiteSpace = WhiteSpace.Normal;
        l.style.marginLeft = 0; l.style.marginRight = 0; l.style.marginTop = 0; l.style.marginBottom = 0;
        l.style.paddingLeft = 0; l.style.paddingRight = 0; l.style.paddingTop = 0; l.style.paddingBottom = 0;
        if (bold) l.style.unityFontStyleAndWeight = FontStyle.Bold;
        return l;
    }

    /// <summary>Petite ligne en capitales espacées (rubrique, étiquette).</summary>
    internal static Label Cap(string t, Color c)
    {
        var l = Text(t.ToUpperInvariant(), 12, c, true);
        if (FontSource != null) l.style.unityFontDefinition = FontSource.resolvedStyle.unityFontDefinition;
        l.style.letterSpacing = 3;
        return l;
    }

    /// <summary>Grand titre d'affiche, en capitales.</summary>
    internal static Label Big(string t, int size, Color c)
    {
        var l = Text(t.ToUpperInvariant(), size, c, true);
        if (FontSource != null) l.style.unityFontDefinition = FontSource.resolvedStyle.unityFontDefinition;
        l.style.marginTop = -size * 0.12f;
        return l;
    }

    /// <summary>Étiquette encadrée (« SAMEDI », « EXTÉRIEUR ») ; pleine en ambre pour la première.</summary>
    internal static Label Chip(string t, bool full)
    {
        var l = Text(t.ToUpperInvariant(), 12, full ? Night : Text_, true);
        l.style.letterSpacing = 1;
        l.style.backgroundColor = full ? Amber : Clear;
        Border(l, full ? Amber : new Color(1f, 1f, 1f, 0.28f), 1);
        Pad(l, 10, 4);
        l.style.marginRight = 8;
        return l;
    }

    internal static VisualElement Row()
    {
        var r = new VisualElement();
        r.style.flexDirection = FlexDirection.Row;
        r.style.alignItems = Align.Center;
        return r;
    }

    /// <summary>Carte : panneau bleu nuit, liseré ambre en tête, qui prend sa part de la rangée.</summary>
    internal static VisualElement Card(Color accent)
    {
        var c = new VisualElement();
        c.style.flexGrow = 1; c.style.flexShrink = 1; c.style.flexBasis = 0;
        c.style.backgroundColor = Panel;
        c.style.overflow = Overflow.Hidden;
        Border(c, Line, 1);
        c.style.borderTopWidth = 3;
        c.style.borderTopColor = accent;
        Pad(c, 18, 14);
        return c;
    }

    internal static VisualElement Rule(float gap = 8)
    {
        var r = new VisualElement();
        r.style.height = 1;
        r.style.backgroundColor = Line;
        r.style.marginTop = gap; r.style.marginBottom = gap;
        return r;
    }

    internal static VisualElement Dot(string tone)
    {
        var b = new VisualElement();
        b.style.width = 9; b.style.height = 9; b.style.marginTop = 6; b.style.marginRight = 10; b.style.flexShrink = 0;
        b.style.backgroundColor = Tone(tone);
        return b;
    }

    // ---------- boutons ----------

    /// <summary>Bouton principal : ambre, texte bleu nuit (jamais de blanc sur l'ambre).</summary>
    internal static Button Primary(string t, Action click, Action<Exception> fail) => Btn(t, click, fail, Amber, Night, Amber);

    /// <summary>Bouton discret : filet clair sur le fond.</summary>
    internal static Button Ghost(string t, Action click, Action<Exception> fail) => Btn(t, click, fail, Clear, Text_, new Color(1f, 1f, 1f, 0.4f));

    static Button Btn(string t, Action click, Action<Exception> fail, Color bg, Color fg, Color edge)
    {
        var b = new Button { text = t.ToUpperInvariant() };
        b.style.fontSize = 13;
        b.style.color = fg;
        b.style.backgroundColor = bg;
        b.style.unityFontStyleAndWeight = FontStyle.Bold;
        b.style.unityTextAlign = TextAnchor.MiddleCenter;
        b.style.letterSpacing = 1;
        b.style.minHeight = 30;
        b.style.marginLeft = 0; b.style.marginRight = 8; b.style.marginTop = 0; b.style.marginBottom = 0;
        b.style.alignSelf = Align.FlexStart;
        Pad(b, 14, 4);
        Round(b, 0);
        Border(b, edge, 1);
        var hover = bg.a > 0.5f ? new Color(1f, 0.8f, 0.5f, 1f) : PanelHi;
        b.RegisterCallback<MouseEnterEvent>((EventCallback<MouseEnterEvent>)(_ => b.style.backgroundColor = hover));
        b.RegisterCallback<MouseLeaveEvent>((EventCallback<MouseLeaveEvent>)(_ => b.style.backgroundColor = bg));
        b.add_clicked((Il2CppSystem.Action)(() =>
        {
            try { click(); } catch (Exception e) { fail(e); }
        }));
        return b;
    }

    /// <summary>Entrée du menu du haut : l'écran ouvert en ambre, souligné.</summary>
    internal static Button Nav(string t, bool active, Action click, Action<Exception> fail)
    {
        var b = new Button { text = t.ToUpperInvariant() };
        b.style.fontSize = 15;
        b.style.color = active ? Amber : Text_;
        b.style.unityFontStyleAndWeight = FontStyle.Bold;
        b.style.letterSpacing = 1;
        b.style.backgroundColor = Clear;
        b.style.marginLeft = 0; b.style.marginRight = 26; b.style.marginTop = 0; b.style.marginBottom = 0;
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
