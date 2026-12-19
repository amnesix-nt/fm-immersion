extern alias UnityCore;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using UnityCore::UnityEngine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Archivix;

// Fondations du skin « La Marge » (étape 0 du cahier de conception du 19/12/2026).
//
// - Un seul interrupteur : F9 retire tout ce que FM Immersion pose dans les écrans du jeu (marge, repères, case du
//   Portail) et le remet. Le plugin ne repeint plus les couleurs du jeu en mémoire et ne retouche plus ses éléments
//   (l'ancien habillage « Direct TV » est retiré) : jeu d'origine = rien à restaurer d'autre que nos ajouts.
// - Une mesure : le temps que nos écrans prennent sur le thread du jeu, par image, noté dans le journal toutes les
//   10 s avec le réglage SkinMesure.
// - Les visages : lus sur le disque hors du thread du jeu, décodés un par image, gardés dans un cache borné.
public class Skin : MonoBehaviour
{
    public Skin(IntPtr p) : base(p) { }

    /// <summary>F9 : ce que FM Immersion ajoute aux écrans du jeu est-il affiché ?</summary>
    internal static volatile bool On = true;

    void Update()
    {
        try
        {
            var kb = Keyboard.current;
            if (kb != null && kb.f9Key.wasPressedThisFrame)
            {
                On = !On;
                Plugin.Log.LogInfo(On ? "FM Immersion : affichage en jeu remis (F9)." : "FM Immersion : tout est retiré, écrans du jeu d'origine (F9).");
            }
            var t0 = Meter.Start();
            Faces.Pump();
            Meter.Stop(t0);
            Meter.Frame();
        }
        catch (Exception e)
        {
            if (_errors++ < 3) Plugin.Log.LogWarning($"Skin : {e.GetType().Name} {e.Message}");
        }
    }

    int _errors;
}

/// <summary>Temps passé par nos écrans sur le thread du jeu : moyenne par image et pire image, par tranche de 10 s.</summary>
internal static class Meter
{
    static long _total, _frame, _worst;
    static int _frames;
    static float _reportAt;

    /// <summary>Dernière mesure, en clair (vide tant qu'aucune tranche n'est finie).</summary>
    internal static string Last = "";

    internal static long Start() => Stopwatch.GetTimestamp();

    internal static void Stop(long t0) => _frame += Stopwatch.GetTimestamp() - t0;

    /// <summary>Fin d'image (appelée une fois par image par Skin).</summary>
    internal static void Frame()
    {
        _total += _frame;
        if (_frame > _worst) _worst = _frame;
        _frame = 0;
        _frames++;
        if (Time.unscaledTime < _reportAt) return;
        _reportAt = Time.unscaledTime + 10f;
        if (_frames > 0)
        {
            var ms = 1000.0 / Stopwatch.Frequency;
            Last = $"{_total * ms / _frames:0.000} ms par image en moyenne, pire image {_worst * ms:0.0} ms, {_frames} images";
            if (Plugin.SkinMeasure) Plugin.Log.LogInfo("FM Immersion, coût en jeu : " + Last + ".");
        }
        _total = 0; _worst = 0; _frames = 0;
    }
}

/// <summary>Visages (PNG ou JPG du PC du joueur, 4 Mo au plus) : lecture hors du thread du jeu, un décodage par image.</summary>
internal static class Faces
{
    sealed class Entry
    {
        public Texture2D? Tex;
        public bool Loading;
        public long Used;
    }

    const int Max = 48;
    static readonly Dictionary<string, Entry> Cache = new();
    static readonly ConcurrentQueue<(string Path, byte[]? Bytes)> Ready = new();
    static long _clock;
    static int _loading;
    static bool _dirty;

    /// <summary>Augmente quand des visages demandés sont arrivés (ou ont été retirés du cache) : l'écran se redessine une fois.</summary>
    internal static int Revision;

    /// <summary>Le visage s'il est déjà prêt ; sinon rien, et il est demandé (Revision change à son arrivée).</summary>
    internal static Texture2D? Get(string path)
    {
        if (path.Length == 0) return null;
        if (Cache.TryGetValue(path, out var e))
        {
            e.Used = ++_clock;
            return e.Tex;
        }
        Cache[path] = new Entry { Loading = true, Used = ++_clock };
        _loading++;
        ThreadPool.QueueUserWorkItem(_ =>
        {
            byte[]? bytes = null;
            try
            {
                var ext = Path.GetExtension(path).ToLowerInvariant();
                if (Path.IsPathRooted(path) && (ext == ".png" || ext == ".jpg") && File.Exists(path) && new FileInfo(path).Length <= 4 * 1024 * 1024)
                    bytes = File.ReadAllBytes(path);
            }
            catch { bytes = null; }
            Ready.Enqueue((path, bytes));
        });
        return null;
    }

    /// <summary>Thread du jeu, une fois par image : décode au plus un visage arrivé.</summary>
    internal static void Pump()
    {
        if (Ready.TryDequeue(out var item))
        {
            _loading--;
            if (Cache.TryGetValue(item.Path, out var e))
            {
                e.Loading = false;
                if (item.Bytes != null)
                {
                    var tex = new Texture2D(2, 2);
                    if (ImageConversion.LoadImage(tex, item.Bytes)) { tex.hideFlags = HideFlags.HideAndDontSave; e.Tex = tex; _dirty = true; }
                    else UnityCore::UnityEngine.Object.Destroy(tex);
                }
            }
            return;
        }
        if (_loading > 0 || !_dirty) return;
        _dirty = false;
        Evict();
        Revision++;
    }

    // Cache borné : au-delà de 48 visages, les moins récemment demandés sont détruits (l'écran se redessine juste après
    // et redemande ceux qu'il montre).
    static void Evict()
    {
        while (Cache.Count > Max)
        {
            string? oldest = null;
            var used = long.MaxValue;
            foreach (var (k, v) in Cache)
                if (!v.Loading && v.Used < used) { used = v.Used; oldest = k; }
            if (oldest == null) return;
            var tex = Cache[oldest].Tex;
            Cache.Remove(oldest);
            if (tex != null) UnityCore::UnityEngine.Object.Destroy(tex);
        }
    }
}
