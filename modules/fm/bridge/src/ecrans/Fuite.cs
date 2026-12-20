using System;
using System.Collections.Generic;
using System.Threading;
using SI.Bindable;
using SI.Core;
using SI.Interop;

namespace Archivix;

// Essai local (dossier de test seulement) : la grande lecture du plugin coûte plus cher à chaque passage d'une même
// session de jeu (journal du 20/12/2026 : 1,3 s de thread du jeu au lancement, 50 s après 140 lectures). Hypothèse : chaque
// demande crée un nœud dans l'arbre de liaisons du jeu, et nous ne retirons que le rappel (Unbind), jamais le nœud.
// « fuite.demande » contient le numéro de l'essai :
//   1 : une demande, son chemin, existe-t-elle encore après Unbind ? (ne retire rien)
//   2 : pareil, puis Remove du nœud : existe-t-il encore ?
//   3 N : trois paquets de N demandes à l'ancienne, temps de thread du jeu de chacun (la fuite se voit s'il monte)
//   nettoie [0] : allume (ou coupe) le retrait des nœuds dans les lectures du plugin lui-même
//   4 N : trois paquets de N demandes, nœud retiré après chaque réponse (doit rester plat)
static class Fuite
{
    static Il2CppSystem.Object? _owner;
    static volatile bool _busy, _built;
    static string _prop = "Name";

    internal static void Poll()
    {
        if (_busy) return;
        string ask;
        try
        {
            var f = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "fmimmersion-ecrans", "fuite.demande");
            if (!System.IO.File.Exists(f)) return;
            ask = System.IO.File.ReadAllText(f).Trim();
            System.IO.File.Delete(f);
        }
        catch { return; }
        if (Plugin.InMatch || Plugin.Reading) { Plugin.Log.LogInfo("Fuite : pas maintenant (match ou lecture du plugin en cours)."); return; }
        var parts = ask.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && parts[0] == "nettoie")
        {
            // Par réflexion : le plugin installé peut être plus ancien que ces vues et ne pas avoir ce réglage.
            var fld = typeof(Plugin).GetField("CleanRequests", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            bool on = parts.Length < 2 || parts[1] != "0";
            fld?.SetValue(null, on);
            Plugin.Log.LogInfo(fld == null ? "Fuite : ce plugin n'a pas le retrait des nœuds." : $"Fuite : retrait des nœuds après réponse = {on}.");
            return;
        }
        int mode = parts.Length > 0 && int.TryParse(parts[0], out var m) ? m : 1;
        int n = parts.Length > 1 && int.TryParse(parts[1], out var k) ? Math.Clamp(k, 10, 5000) : 1000;
        // 5 à 8 : les mêmes essais 1 à 4 avec une demande construite (BuildRequest + Bind), comme les demandes avec contexte.
        // 9 et 10 : les essais 1 et 5 sur une propriété qui n'existe pas (demande qui ne reçoit jamais de réponse).
        _prop = mode >= 9 ? "FmImmersionSansReponse" : "Name"; if (mode == 9) mode = 1; else if (mode == 10) mode = 5;
        _built = mode >= 5; if (_built) mode -= 4;
        _busy = true;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                var root = MainThread.Run(() => { var r = TypedValue.GetReferenceTypedValue(); r.SetValue(FM.UI.GameReference.GetInstance() ?? new FM.UI.GameReference()); return (TypedValue)r; }).GetAwaiter().GetResult();
                var team = TrainingPlacer.Ask(() => root, "GameCurrentManagerClubTeam", null, 4000);
                if (team == null) { Plugin.Log.LogWarning("Fuite : équipe illisible."); return; }
                if (mode <= 2) One(team, mode == 2);
                else for (int i = 1; i <= 3; i++) Plugin.Log.LogInfo($"Fuite : essai {(_built ? mode + 4 : mode)}, paquet {i} de {n} demandes : {Pack(team, n, mode == 4):0} ms de thread du jeu.");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Fuite : essai interrompu (" + (e.InnerException ?? e).Message.Split('\n')[0] + ")."); }
            finally { _busy = false; }
        });
    }

    static void One(TypedValue team, bool remove)
    {
        Bindings.Key key = default; Bindings.ValueChangedCallback? cb = null; int hits = 0;
        MainThread.Run(() =>
        {
            var b = GameSubsystems.Get<BindingSubsystem>();
            _owner ??= new Il2CppSystem.Object();
            cb = (Action<Bindings.Key, TypedValue>)((k, v) => Interlocked.Increment(ref hits));
            key = Req(b, team, cb);
            Plugin.Log.LogInfo($"Fuite : demande posée, chemin « {PathOf(b, key)} », existe = {Ex(b, key)}.");
            return 0;
        }).GetAwaiter().GetResult();
        Thread.Sleep(800);
        MainThread.Run(() =>
        {
            var b = GameSubsystems.Get<BindingSubsystem>();
            var kk = key;
            b.Unbind(ref kk, cb!);
            Plugin.Log.LogInfo($"Fuite : {hits} réponse(s) ; après Unbind, existe = {Ex(b, key)}.");
            return 0;
        }).GetAwaiter().GetResult();
        Thread.Sleep(800);
        MainThread.Run(() =>
        {
            var b = GameSubsystems.Get<BindingSubsystem>();
            Plugin.Log.LogInfo($"Fuite : une image plus tard, existe = {Ex(b, key)}.");
            if (!remove) return 0;
            { var k2 = key; b.Remove(ref k2); }
            Plugin.Log.LogInfo($"Fuite : après Remove, existe = {Ex(b, key)}.");
            return 0;
        }).GetAwaiter().GetResult();
    }

    static Bindings.Key Req(Bindings b, TypedValue team, Bindings.ValueChangedCallback cb) => _built
        ? BindingUtils.BuildRequest(b, team).Bind(Il2CppSystem.MemoryExtensions.AsSpan(_prop), _owner, cb)
        : BindingUtils.Request(b, team, _prop, _owner, cb);

    static bool Ex(Bindings b, Bindings.Key key) { var k = key; return b.Exists(ref k); }

    static string PathOf(Bindings b, Bindings.Key key)
    {
        try { var k = key; return b.GetPathDebug(ref k) ?? ""; } catch (Exception e) { return "? " + e.GetType().Name; }
    }

    /// <summary>N demandes par tranches de 40 par image ; rend le temps passé sur le thread du jeu (pose, réponses, retraits).</summary>
    static double Pack(TypedValue team, int n, bool remove)
    {
        long ticks = 0; int left = n;
        using var done = new CountdownEvent(n);
        for (int off = 0; off < n; off += 40)
        {
            int count = Math.Min(40, n - off);
            MainThread.Enqueue(() =>
            {
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                var b = GameSubsystems.Get<BindingSubsystem>();
                _owner ??= new Il2CppSystem.Object();
                for (int i = 0; i < count; i++)
                {
                    Bindings.ValueChangedCallback? cb = null; int seen = 0;
                    cb = (Action<Bindings.Key, TypedValue>)((k, v) =>
                    {
                        if (Interlocked.Exchange(ref seen, 1) != 0) return;
                        var key = k;
                        MainThread.Enqueue(() =>
                        {
                            long t1 = System.Diagnostics.Stopwatch.GetTimestamp();
                            try { b.Unbind(ref key, cb!); if (remove) b.Remove(ref key); } catch { }
                            Interlocked.Add(ref ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t1);
                            try { done.Signal(); } catch { }
                        });
                    });
                    try { Req(b, team, cb); } catch { try { done.Signal(); } catch { } }
                }
                Interlocked.Add(ref ticks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
            });
        }
        done.Wait(60_000);
        _ = left;
        return ticks * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
    }
}
