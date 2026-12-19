extern alias UnityCore;
using System;
using System.IO;
using System.Reflection;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using UnityEngine.TextCore.Text;
using UnityEngine.UIElements;

namespace Archivix;

// Skin « Direct TV » de FM Immersion dans FM27 (0.12.0, direction choisie par le joueur le 19/12/2026) : l'habillage
// d'une soirée de match à la télévision. Bandeaux inclinés rouge / blanc / bleu, très gros titres en capitales
// étroites, portraits sur fond bleu avec le numéro du maillot, synthés blancs sous les visages, fil blanc en bas
// d'écran, lumière de plateau en fond. Création originale de FM Immersion : rien n'est repris d'un autre skin ni d'une
// chaîne, aucun fichier du jeu n'est modifié.
// - Police des titres : Big Shoulders Display ExtraBold (SIL Open Font License, assets/BigShouldersDisplay-OFL.txt),
//   embarquée dans la DLL, copiée dans le cache de BepInEx et chargée par TextCore. Si elle ne se charge pas, les
//   titres gardent la police du menu du jeu.
// - UI Toolkit n'incline pas un élément : les bords penchés sont de petites textures triangulaires faites en mémoire
//   (« coin » plein pour un bandeau posé sur n'importe quel fond, « cache » de la couleur du fond pour une carte).
internal static class Direct
{
    internal static readonly Color Black = new(0.02f, 0.027f, 0.047f, 1f);       // #05070C fond du plateau
    internal static readonly Color Glass = new(0f, 0f, 0f, 0.62f);               // panneaux posés sur le plateau
    internal static readonly Color Blue = new(0.043f, 0.239f, 0.569f, 1f);       // #0B3D91 bandeaux
    internal static readonly Color BlueHi = new(0.114f, 0.357f, 0.847f, 1f);     // #1D5BD8 filets
    internal static readonly Color CardBlue = new(0.059f, 0.184f, 0.431f, 1f);   // #0F2F6E fond des portraits
    internal static readonly Color CardDeep = new(0.031f, 0.102f, 0.239f, 1f);   // #081A3D bas des portraits
    internal static readonly Color Red = new(0.882f, 0.114f, 0.18f, 1f);         // #E11D2E direct, fil
    internal static readonly Color RedDeep = new(0.353f, 0.055f, 0.094f, 1f);    // #5A0E18 portrait adverse
    internal static readonly Color White = new(1f, 1f, 1f, 1f);
    internal static readonly Color Ink = Black;                                  // texte sur le blanc et sur l'ambre
    internal static readonly Color FaceTint = new(0.74f, 0.84f, 1f, 1f);         // photos refroidies, façon plateau
    internal static readonly Color Edge = new(1f, 1f, 1f, 0.13f);

    /// <summary>Pente des bandeaux : largeur du coin pour une hauteur donnée (12° environ).</summary>
    internal static float Slant(float h) => (float)Math.Round(h * 0.21f);

    // ---------- police des titres ----------

    static bool _fontTried;
    static FontAsset? _fontAsset;

    static FontAsset? TitleFont()
    {
        if (_fontTried) return _fontAsset;
        _fontTried = true;
        try
        {
            var path = Path.Combine(BepInEx.Paths.CachePath, "fmimmersion-titres-1.ttf");
            if (!File.Exists(path))
            {
                using var src = Assembly.GetExecutingAssembly().GetManifestResourceStream("fmi.titres.ttf");
                if (src == null) { Plugin.Log.LogWarning("Skin Direct : police des titres absente de la DLL."); return null; }
                Directory.CreateDirectory(BepInEx.Paths.CachePath);
                using var dst = File.Create(path);
                src.CopyTo(dst);
            }
            var fa = FontAsset.CreateFontAsset(path, 0, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024);
            if (fa == null) { Plugin.Log.LogWarning("Skin Direct : police des titres refusée par le jeu, celle du menu est gardée."); return null; }
            fa.hideFlags = HideFlags.HideAndDontSave;
            _fontAsset = fa;
            Plugin.Log.LogInfo("Skin Direct : police des titres chargée.");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Skin Direct : police des titres impossible ({e.GetType().Name} {e.Message}), celle du menu est gardée."); }
        return _fontAsset;
    }

    /// <summary>Met la police des titres sur un texte (ou celle du menu du jeu si la nôtre n'a pas pu être chargée).</summary>
    internal static void Font(VisualElement l)
    {
        var fa = TitleFont();
        if (fa != null) l.style.unityFontDefinition = FontDefinition.FromSDFFont(fa);
        else if (Affiche.FontSource != null) l.style.unityFontDefinition = Affiche.FontSource.resolvedStyle.unityFontDefinition;
    }

    /// <summary>Texte de titre : capitales étroites, sur une ligne.</summary>
    internal static Label T(string t, float size, Color c, bool italic = false)
    {
        var l = Affiche.Text(t.ToUpperInvariant(), (int)size, c);
        Font(l);
        l.style.whiteSpace = WhiteSpace.NoWrap;
        if (italic) l.style.unityFontStyleAndWeight = FontStyle.Italic;
        return l;
    }

    /// <summary>Coupe un titre en deux lignes, à l'espace le plus proche du milieu (« La compo » / « du coach »).</summary>
    internal static (string, string) TwoLines(string title)
    {
        var s = title.Trim();
        var best = -1;
        for (var i = 0; i < s.Length; i++)
            if (s[i] == ' ' && (best < 0 || Math.Abs(i - s.Length / 2) < Math.Abs(best - s.Length / 2))) best = i;
        return best < 0 ? (s, "") : (s[..best], s[(best + 1)..]);
    }

    /// <summary>Nom court pour un synthé : le nom de famille (tout ce qui suit le prénom).</summary>
    internal static string Short(string name)
    {
        var s = name.Trim();
        var i = s.IndexOf(' ');
        return i > 0 && i < s.Length - 1 ? s[(i + 1)..] : s;
    }

    // ---------- textures faites en mémoire ----------

    static Texture2D? _wedgeL, _wedgeR, _maskL, _maskR, _fade, _studio;

    static Texture2D Make(int w, int h, Func<int, int, Color> f)
    {
        var t = new Texture2D(w, h);
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
                t.SetPixel(x, y, f(x, y));
        t.wrapMode = TextureWrapMode.Clamp;
        t.Apply();
        t.hideFlags = HideFlags.HideAndDontSave;
        return t;
    }

    static float C01(float v) => v < 0f ? 0f : v > 1f ? 1f : v;

    const int TW = 16, TH = 64;
    // Part du pixel (x, y) à droite de la ligne penchée qui va du coin bas gauche au coin haut droit (y = 0 en bas).
    static float Right(int x, int y) => C01(x + 1f - (y + 0.5f) / TH * TW);
    static Color A(float a) => new(1f, 1f, 1f, a);

    /// <summary>Coin gauche d'un bandeau penché « /▮ » (plein à droite de la pente).</summary>
    internal static Texture2D WedgeL => _wedgeL ??= Make(TW, TH, (x, y) => A(Right(x, y)));
    /// <summary>Coin droit d'un bandeau penché « ▮/ » (plein à gauche de la pente).</summary>
    internal static Texture2D WedgeR => _wedgeR ??= Make(TW, TH, (x, y) => A(1f - Right(x, y)));
    static Texture2D MaskL => _maskL ??= WedgeR;
    static Texture2D MaskR => _maskR ??= WedgeL;
    /// <summary>Fondu vertical : transparent en haut, plein en bas.</summary>
    internal static Texture2D Fade => _fade ??= Make(2, 64, (_, y) => A(C01(1f - y / 40f)));

    /// <summary>Fond de plateau : noir bleuté, deux halos bleus et trois faisceaux penchés. Petite image, étirée.</summary>
    internal static Texture2D Studio => _studio ??= Make(256, 108, (x, y) =>
    {
        var u = x / 255f;
        var v = 1f - y / 107f; // 0 en haut
        float Halo(float cx, float cy, float rx, float ry)
        {
            var dx = (u - cx) / rx;
            var dy = (v - cy) / ry;
            return C01(1f - MathF.Sqrt(dx * dx + dy * dy));
        }
        float Beam(float at, float strength)
        {
            // Faisceau qui descend vers la gauche, large en haut, qui s'éteint vers le bas.
            var d = Math.Abs(u - (at - v * 0.19f)) / 0.055f;
            return C01(1f - d) * C01(1f - v * 0.9f) * strength;
        }
        var top = Halo(0.3f, 0f, 0.62f, 0.95f);
        var low = Halo(0.95f, 1f, 0.5f, 0.9f);
        var beams = Beam(0.16f, 0.3f) + Beam(0.58f, 0.2f) + Beam(0.88f, 0.14f);
        var r = Black.r + top * top * 0.02f + beams * 0.1f;
        var g = Black.g + top * top * 0.2f + low * low * 0.13f + beams * 0.22f;
        var b = Black.b + top * top * 0.5f + low * low * 0.34f + beams * 0.5f;
        return new Color(C01(r), C01(g), C01(b), 1f);
    });

    /// <summary>Pose le fond de plateau sur un élément (image étirée sur toute sa surface).</summary>
    internal static void StudioOn(VisualElement e)
    {
        e.style.backgroundColor = Black;
        e.style.backgroundImage = new StyleBackground(Studio);
        e.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
    }

    static VisualElement Tri(Texture2D tex, Color tint, float w)
    {
        var e = new VisualElement { pickingMode = PickingMode.Ignore };
        e.style.width = w;
        e.style.flexShrink = 0;
        e.style.backgroundImage = new StyleBackground(tex);
        e.style.unityBackgroundImageTintColor = tint;
        return e;
    }

    // ---------- bandeaux ----------

    /// <summary>
    /// Bandeau penché en plusieurs segments de couleur (« CE SOIR » rouge, le club en blanc, le reste en bleu).
    /// Les bords et les jointures sont inclinés ; il se pose sur n'importe quel fond.
    /// </summary>
    internal static VisualElement Banner(float h, params (string Text, Color Bg, Color Fg)[] parts)
    {
        var row = new VisualElement { pickingMode = PickingMode.Ignore };
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Stretch;
        row.style.alignSelf = Align.FlexStart;
        row.style.height = h;
        row.style.flexShrink = 1;
        row.style.overflow = Overflow.Hidden;
        var s = Slant(h);
        for (var i = 0; i < parts.Length; i++)
        {
            var p = parts[i];
            if (i == 0) row.Add(Tri(WedgeL, p.Bg, s));
            else
            {
                // Jointure penchée : la couleur d'avant à gauche de la pente, celle-ci à droite.
                var j = Tri(WedgeR, parts[i - 1].Bg, s);
                j.style.backgroundColor = p.Bg;
                j.style.marginLeft = -0.5f;
                row.Add(j);
            }
            var l = T(p.Text, (float)Math.Round(h * 0.66f), p.Fg, true);
            l.style.backgroundColor = p.Bg;
            l.style.unityTextAlign = TextAnchor.MiddleCenter;
            l.style.paddingLeft = h * 0.22f; l.style.paddingRight = h * 0.3f;
            l.style.marginLeft = -0.5f;
            l.style.flexShrink = i == parts.Length - 1 ? 1 : 0;
            l.style.overflow = Overflow.Hidden;
            row.Add(l);
        }
        if (parts.Length > 0)
        {
            var end = Tri(WedgeR, parts[^1].Bg, s);
            end.style.marginLeft = -0.5f;
            row.Add(end);
        }
        return row;
    }

    /// <summary>Bouton en bandeau penché (onglet ouvert, action principale).</summary>
    internal static Button SkewButton(string t, float h, Color bg, Color fg, Action click, Action<Exception> fail)
    {
        var b = new Button { text = "" };
        b.style.backgroundColor = Affiche.Clear;
        b.style.marginLeft = 0; b.style.marginRight = 10; b.style.marginTop = 0; b.style.marginBottom = 0;
        Affiche.Pad(b, 0, 0);
        Affiche.Round(b, 0);
        Affiche.Border(b, Affiche.Clear, 0);
        b.style.flexShrink = 0;
        b.Add(Banner(h, (t, bg, fg)));
        b.add_clicked((Il2CppSystem.Action)(() =>
        {
            try { click(); } catch (Exception e) { fail(e); }
        }));
        return b;
    }

    /// <summary>Bouton de texte seul (onglet fermé, action discrète), dans la police des titres.</summary>
    internal static Button TextButton(string t, float size, Color fg, Action click, Action<Exception> fail)
    {
        var b = new Button { text = t.ToUpperInvariant() };
        Font(b);
        b.style.fontSize = size;
        b.style.color = fg;
        b.style.backgroundColor = Affiche.Clear;
        b.style.marginLeft = 0; b.style.marginRight = 22; b.style.marginTop = 0; b.style.marginBottom = 0;
        Affiche.Pad(b, 4, 2);
        Affiche.Round(b, 0);
        Affiche.Border(b, Affiche.Clear, 0);
        b.style.flexShrink = 0;
        b.RegisterCallback<MouseEnterEvent>((EventCallback<MouseEnterEvent>)(_ => b.style.color = White));
        b.RegisterCallback<MouseLeaveEvent>((EventCallback<MouseLeaveEvent>)(_ => b.style.color = fg));
        b.add_clicked((Il2CppSystem.Action)(() =>
        {
            try { click(); } catch (Exception e) { fail(e); }
        }));
        return b;
    }

    /// <summary>Panneau blanc au bord gauche penché (la parole de l'adjoint, en direct) : rend le corps à remplir.</summary>
    internal static VisualElement WhitePanel(out VisualElement body, float slant = 16f)
    {
        var row = new VisualElement();
        row.style.flexDirection = FlexDirection.Row;
        row.style.alignItems = Align.Stretch;
        row.style.overflow = Overflow.Hidden;
        row.Add(Tri(WedgeL, White, slant));
        body = new VisualElement();
        body.style.flexGrow = 1; body.style.flexShrink = 1; body.style.flexBasis = 0;
        body.style.backgroundColor = White;
        body.style.marginLeft = -0.5f;
        body.style.overflow = Overflow.Hidden;
        body.style.paddingLeft = 6; body.style.paddingRight = 14; body.style.paddingTop = 8; body.style.paddingBottom = 9;
        row.Add(body);
        return row;
    }

    /// <summary>Panneau de verre sombre, filet bleu en tête et titre en bandeau bleu : rend le corps à remplir.</summary>
    internal static VisualElement GlassCard(string title, out VisualElement body)
    {
        var c = new VisualElement();
        c.style.flexGrow = 1; c.style.flexShrink = 1; c.style.flexBasis = 0;
        c.style.backgroundColor = Glass;
        c.style.borderTopWidth = 3; c.style.borderTopColor = BlueHi;
        c.style.overflow = Overflow.Hidden;
        var head = Banner(22, (title, Blue, White));
        head.style.marginLeft = -Slant(22);
        c.Add(head);
        body = new VisualElement();
        body.style.flexGrow = 1; body.style.flexShrink = 1;
        body.style.overflow = Overflow.Hidden;
        Affiche.Pad(body, 16, 10);
        c.Add(body);
        return c;
    }

    // ---------- portraits ----------

    /// <summary>
    /// Vignette serrée d'un joueur, pour les bandeaux fins et les listes : petite photo à gauche, puis l'étiquette et le
    /// nom sur une ligne, le verdict (et la ligne discrète) dessous. Même hauteur que la photo, jamais plus.
    /// </summary>
    internal static VisualElement Chip(Texture2D? photo, string name, string tag, string line, Color lineColor, int number, float h, string sub = "")
    {
        var c = new VisualElement();
        c.style.flexDirection = FlexDirection.Row;
        c.style.alignItems = Align.Stretch;
        c.style.flexGrow = 1; c.style.flexShrink = 1; c.style.flexBasis = 0;
        c.style.height = h;
        c.style.backgroundColor = new Color(1f, 1f, 1f, 0.05f);
        c.style.overflow = Overflow.Hidden;

        var ph = new VisualElement();
        ph.style.width = (float)Math.Round(h * 0.84f); ph.style.flexShrink = 0;
        ph.style.backgroundColor = CardBlue;
        ph.style.justifyContent = Justify.Center;
        ph.style.overflow = Overflow.Hidden;
        if (photo != null)
        {
            ph.style.backgroundImage = new StyleBackground(photo);
            ph.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            ph.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Top);
        }
        else
        {
            var init = T(number > 0 ? number.ToString() : name.Length > 0 ? name[..1] : "?", h * 0.46f, White);
            init.style.unityTextAlign = TextAnchor.MiddleCenter;
            init.style.opacity = 0.55f;
            ph.Add(init);
        }
        c.Add(ph);

        var tx = new VisualElement();
        tx.style.flexGrow = 1; tx.style.flexShrink = 1; tx.style.flexBasis = 0;
        tx.style.justifyContent = Justify.Center;
        tx.style.paddingLeft = 6; tx.style.paddingRight = 4;
        tx.style.overflow = Overflow.Hidden;
        var top = new VisualElement();
        top.style.flexDirection = FlexDirection.Row;
        top.style.alignItems = Align.Center;
        top.style.overflow = Overflow.Hidden;
        if (tag.Length > 0)
        {
            var tg = T(tag, 11, Ink);
            tg.style.backgroundColor = Affiche.Amber;
            tg.style.paddingLeft = 3; tg.style.paddingRight = 3;
            tg.style.marginRight = 5;
            tg.style.flexShrink = 0;
            top.Add(tg);
        }
        var nm = T(name, 15, White);
        nm.style.flexShrink = 1;
        nm.style.overflow = Overflow.Hidden;
        top.Add(nm);
        tx.Add(top);
        if (sub.Length > 0)
        {
            var sb = Affiche.Text(sub, 10, new Color(1f, 1f, 1f, 0.62f));
            sb.style.whiteSpace = WhiteSpace.NoWrap;
            sb.style.overflow = Overflow.Hidden;
            tx.Add(sb);
        }
        if (line.Length > 0)
        {
            var vd = Affiche.Text(line, 11, lineColor, true);
            vd.style.whiteSpace = WhiteSpace.NoWrap;
            vd.style.overflow = Overflow.Hidden;
            tx.Add(vd);
        }
        c.Add(tx);
        return c;
    }

    /// <summary>
    /// Carte portrait façon présentation des équipes : photo refroidie sur fond bleu, numéro en grand, synthé blanc
    /// (étiquette ambre ou rouge, nom en capitales) et ligne de verdict. `maskBg` non nul : bords penchés, par deux
    /// caches de la couleur du fond uni sur lequel la carte est posée.
    /// </summary>
    internal static VisualElement Portrait(Texture2D? photo, string name, string tag, string line, Color lineColor, int number, bool rival, float nameSize, Color? maskBg, string sub = "")
    {
        var c = new VisualElement();
        c.style.flexGrow = 1; c.style.flexShrink = 1; c.style.flexBasis = 0;
        c.style.backgroundColor = rival ? RedDeep : CardBlue;
        c.style.overflow = Overflow.Hidden;

        var ph = new VisualElement();
        ph.style.flexGrow = 1; ph.style.flexShrink = 1; ph.style.flexBasis = 0;
        ph.style.justifyContent = Justify.Center;
        ph.style.overflow = Overflow.Hidden;
        if (photo != null)
        {
            ph.style.backgroundImage = new StyleBackground(photo);
            ph.style.backgroundSize = new BackgroundSize(BackgroundSizeType.Cover);
            ph.style.backgroundPositionY = new BackgroundPosition(BackgroundPositionKeyword.Top);
            ph.style.unityBackgroundImageTintColor = rival ? new Color(1f, 0.8f, 0.8f, 1f) : FaceTint;
        }
        else
        {
            // Pas de photo : l'initiale en très grand, en filigrane.
            var init = T(name.Length > 0 ? name[..1] : "?", nameSize * 4.2f, White);
            init.style.unityTextAlign = TextAnchor.MiddleCenter;
            init.style.opacity = 0.22f;
            ph.Add(init);
        }
        // Le bas de la photo se fond dans la carte, sous le synthé.
        var fade = new VisualElement { pickingMode = PickingMode.Ignore };
        fade.style.position = Position.Absolute;
        fade.style.left = 0; fade.style.right = 0; fade.style.bottom = 0;
        fade.style.height = new Length(45, LengthUnit.Percent);
        fade.style.backgroundImage = new StyleBackground(Fade);
        fade.style.unityBackgroundImageTintColor = rival ? RedDeep : CardDeep;
        ph.Add(fade);
        if (number > 0)
        {
            var num = T(number.ToString(), nameSize * 2.7f, White);
            num.style.position = Position.Absolute;
            num.style.right = nameSize * 0.8f; num.style.top = 0;
            num.style.opacity = 0.92f;
            ph.Add(num);
        }
        c.Add(ph);

        // Le synthé : étiquette de couleur, puis le nom en encre sur blanc.
        var lt = new VisualElement();
        lt.style.flexDirection = FlexDirection.Row;
        lt.style.alignItems = Align.Stretch;
        lt.style.flexShrink = 0;
        lt.style.height = (float)Math.Round(nameSize * 1.58f);
        lt.style.backgroundColor = White;
        lt.style.overflow = Overflow.Hidden;
        if (tag.Length > 0)
        {
            var tg = T(tag, (float)Math.Round(nameSize * 0.84f), rival ? White : Ink);
            tg.style.backgroundColor = rival ? Red : Affiche.Amber;
            tg.style.unityTextAlign = TextAnchor.MiddleCenter;
            tg.style.paddingLeft = nameSize * 0.75f; tg.style.paddingRight = nameSize * 0.42f;
            tg.style.flexShrink = 0;
            lt.Add(tg);
        }
        var nm = T(name, nameSize, Ink);
        nm.style.unityTextAlign = TextAnchor.MiddleLeft;
        nm.style.paddingLeft = nameSize * 0.42f;
        nm.style.flexShrink = 1;
        nm.style.overflow = Overflow.Hidden;
        lt.Add(nm);
        c.Add(lt);

        if (sub.Length > 0)
        {
            // Deuxième ligne discrète (âge, club) entre le synthé et le verdict.
            var sb = Affiche.Text(sub, 12, new Color(1f, 1f, 1f, 0.75f));
            sb.style.whiteSpace = WhiteSpace.NoWrap;
            sb.style.overflow = Overflow.Hidden;
            sb.style.flexShrink = 0;
            sb.style.backgroundColor = new Color(0f, 0f, 0f, 0.8f);
            sb.style.paddingLeft = nameSize * 0.75f; sb.style.paddingRight = 4; sb.style.paddingTop = 3;
            c.Add(sb);
        }
        var vd = Affiche.Text(line, (int)Math.Max(12f, Math.Round(nameSize * 0.64f)), lineColor, true);
        vd.style.whiteSpace = WhiteSpace.NoWrap;
        vd.style.overflow = Overflow.Hidden;
        vd.style.flexShrink = 0;
        vd.style.backgroundColor = new Color(0f, 0f, 0f, 0.8f);
        vd.style.paddingLeft = nameSize * 0.75f; vd.style.paddingRight = 4; vd.style.paddingTop = 4; vd.style.paddingBottom = 5;
        c.Add(vd);

        if (maskBg is { } bg)
        {
            const float s = 12f;
            var l = Tri(MaskL, bg, s);
            l.style.position = Position.Absolute;
            l.style.left = -0.5f; l.style.top = 0; l.style.bottom = 0;
            c.Add(l);
            var r = Tri(MaskR, bg, s);
            r.style.position = Position.Absolute;
            r.style.right = -0.5f; r.style.top = 0; r.style.bottom = 0;
            c.Add(r);
        }
        return c;
    }
}
