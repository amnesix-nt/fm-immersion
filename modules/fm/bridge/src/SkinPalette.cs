extern alias UnityCore;
using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

namespace Archivix;

// Skin FM Immersion, couche « palette » (0.9.0, expérimental, réglage SkinEnJeu coupé par défaut) : repeint les écrans
// de FM27 eux-mêmes en bleu nuit et ambre, les couleurs de FM Immersion.
//
// Méthode : rien n'est écrit sur le disque et aucun fichier du jeu n'est modifié. FM27 décrit ses couleurs dans des
// feuilles de style UI Toolkit chargées en mémoire (dont une feuille de variables de couleurs commune à tous les
// écrans). Le plugin relit ces feuilles toutes les deux secondes et remplace, dans leur table de couleurs, les violets
// et mauves du thème d'origine : les foncés deviennent bleu nuit, les vifs un ambre soutenu (le texte blanc du jeu y
// reste lisible), les clairs un ambre pâle. Les gris, les verts, les rouges et les couleurs de statut ne bougent pas,
// ni les feuilles des compétitions sous licence. Les tables d'origine sont gardées : F9 remet le thème du jeu, et
// retirer le plugin (ou couper SkinEnJeu) suffit à tout annuler. Création originale : rien n'est repris d'un autre skin.
public class SkinPalette : MonoBehaviour
{
    public SkinPalette(IntPtr p) : base(p) { }

    // Bleu nuit #0F1B2D (teinte 216°) et ambre #FFB547 (teinte 36°).
    const float NightHue = 216f / 360f, AmberHue = 36f / 360f;
    // Feuilles laissées telles quelles : habillages officiels des compétitions.
    static readonly string[] Skip = { "UEFA", "PremierLeague", "Bundesliga", "EFL", "FIFA", "WorldCup", "UnityDefault" };

    readonly Dictionary<int, Color[]> _original = new();
    readonly Dictionary<int, StyleSheet> _sheets = new();
    bool _on = true, _stopped;
    /// <summary>F9 : le skin est-il actif ? L'habillage (SkinChrome) et le cadre (TodayWindow.Frame) s'arrêtent avec lui.</summary>
    internal static volatile bool On = true;
    int _errors;
    float _nextScan;

    void Update()
    {
        if (_stopped) return;
        try
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f9Key.wasPressedThisFrame) Toggle();
            if (!_on || Time.unscaledTime < _nextScan) return;
            _nextScan = Time.unscaledTime + 5f;
            if (Scan() > 0) Refresh();
        }
        catch (Exception e) { Fail("boucle", e); }
    }

    /// <summary>Repeint les feuilles de style pas encore vues. Renvoie leur nombre.</summary>
    int Scan()
    {
        var all = Resources.FindObjectsOfTypeAll<StyleSheet>();
        if (all == null) return 0;
        var done = 0;
        foreach (var sheet in all)
        {
            if (sheet == null) continue;
            var id = sheet.GetInstanceID();
            if (_original.ContainsKey(id)) continue;
            var name = sheet.name ?? "";
            var colors = sheet.colors;
            if (colors == null || colors.Length == 0 || Skipped(name)) { _original[id] = Array.Empty<Color>(); continue; }
            var before = new Color[colors.Length];
            var changed = 0;
            for (var i = 0; i < colors.Length; i++)
            {
                before[i] = colors[i];
                var c = Repaint(before[i]);
                if (c.r != before[i].r || c.g != before[i].g || c.b != before[i].b) { colors[i] = c; changed++; }
            }
            _original[id] = changed > 0 ? before : Array.Empty<Color>();
            if (changed == 0) continue;
            _sheets[id] = sheet;
            Touch(sheet);
            // Les feuilles « inlineStyle » (une par élément, créées sans arrêt) sont repeintes mais ne valent pas un
            // recalcul de tout l'écran : c'est lui qui faisait ramer le jeu toutes les deux secondes.
            if (name == "inlineStyle") continue;
            done++;
            Plugin.Log.LogInfo($"Skin : feuille « {name} » repeinte ({changed} couleurs sur {colors.Length}).");
        }
        return done;
    }

    void Toggle()
    {
        _on = !_on;
        On = _on;
        foreach (var (id, sheet) in _sheets)
        {
            if (sheet == null) continue;
            var colors = sheet.colors;
            var before = _original[id];
            if (colors == null || before.Length != colors.Length) continue;
            for (var i = 0; i < colors.Length; i++) colors[i] = _on ? Repaint(before[i]) : before[i];
            Touch(sheet);
        }
        Refresh();
        Plugin.Log.LogInfo(_on ? "Skin FM Immersion : activé (F9)." : "Skin FM Immersion : thème du jeu remis (F9).");
    }

    // Le jeu garde en cache les styles calculés, repérés par l'empreinte de la feuille : on la change et on prévient.
    void Touch(StyleSheet sheet)
    {
        try { sheet.contentHash = sheet.contentHash + 7919; sheet.MarkAsChanged(); }
        catch (Exception e) { Fail("empreinte", e); }
    }

    /// <summary>Demande à chaque panneau du jeu de recalculer ses styles.</summary>
    void Refresh()
    {
        var docs = UnityCore::UnityEngine.Object.FindObjectsOfType<UIDocument>();
        if (docs == null) return;
        foreach (var doc in docs)
        {
            try
            {
                var root = doc == null ? null : doc.rootVisualElement;
                if (root == null) continue;
                root.IncrementVersion(VersionChangeType.StyleSheet | VersionChangeType.Styles | VersionChangeType.Repaint);
            }
            catch (Exception e) { Fail("rafraîchissement", e); }
        }
    }

    static bool Skipped(string name)
    {
        foreach (var s in Skip) if (name.IndexOf(s, StringComparison.OrdinalIgnoreCase) >= 0) return true;
        return false;
    }

    // ---------- la palette ----------

    /// <summary>Couleur du jeu vers couleur FM Immersion : violets (235° à 335°), gris anthracite des fonds, rose du bouton Continuer.</summary>
    internal static Color Repaint(Color c)
    {
        ToHsv(c, out var h, out var s, out var v);
        var deg = h * 360f;
        // Fonds gris anthracite du jeu (panneaux, tuiles, page) : bleu nuit, un peu relevé pour garder le relief.
        // Les voiles blancs ou noirs (saturation nulle) et les gris clairs ne bougent pas.
        if (v < 0.26f && v > 0.03f && s > 0.04f && s < 0.45f && deg >= 180f && deg < 235f)
            return FromHsv(NightHue, 0.62f, Math.Min(v * 1.35f, 0.32f), c.a);
        // Rose vif du bouton Continuer (341°) : ambre soutenu. Les rouges d'alerte (349° et plus) restent rouges.
        if (s > 0.8f && deg >= 336f && deg <= 346f) return FromHsv(AmberHue, 1f, Math.Min(v, 0.72f), c.a);
        if (s < 0.12f || deg < 235f || deg > 335f) return c;
        // Foncés (fonds violets) : bleu nuit.
        if (v < 0.42f) return FromHsv(NightHue, Math.Min(s, 0.67f), v, c.a);
        // Vifs (boutons, sélection, liserés) : ambre soutenu, où le texte blanc du jeu reste lisible.
        if (s > 0.70f) return FromHsv(AmberHue, 1f, Math.Min(v, 0.72f), c.a);
        // Clairs (textes et voiles mauves) : ambre pâle.
        return FromHsv(AmberHue, s, v, c.a);
    }

    static void ToHsv(Color c, out float h, out float s, out float v)
    {
        var max = Math.Max(c.r, Math.Max(c.g, c.b));
        var min = Math.Min(c.r, Math.Min(c.g, c.b));
        var d = max - min;
        v = max;
        s = max <= 0f ? 0f : d / max;
        if (d <= 0f) { h = 0f; return; }
        if (max == c.r) h = ((c.g - c.b) / d + (c.g < c.b ? 6f : 0f)) / 6f;
        else if (max == c.g) h = ((c.b - c.r) / d + 2f) / 6f;
        else h = ((c.r - c.g) / d + 4f) / 6f;
    }

    static Color FromHsv(float h, float s, float v, float a)
    {
        var i = (int)Math.Floor(h * 6f);
        var f = h * 6f - i;
        float p = v * (1f - s), q = v * (1f - f * s), t = v * (1f - (1f - f) * s);
        return (i % 6) switch
        {
            0 => new Color(v, t, p, a),
            1 => new Color(q, v, p, a),
            2 => new Color(p, v, t, a),
            3 => new Color(p, q, v, a),
            4 => new Color(t, p, v, a),
            _ => new Color(v, p, q, a),
        };
    }

    void Fail(string where, Exception e)
    {
        _errors++;
        Plugin.Log.LogWarning($"Skin : erreur ({where}) {_errors}/10 : {e.GetType().Name} {e.Message}");
        if (_errors == 1) Plugin.Log.LogWarning(e.ToString());
        if (_errors >= 10) { _stopped = true; Plugin.Log.LogError("Skin : trop d'erreurs, palette arrêtée (le thème du jeu reste en place)."); }
    }
}
