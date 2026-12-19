extern alias UnityCore;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Loader;
using UnityCore::UnityEngine;

namespace Archivix;

// Hôte des vues du skin (0.18.0). En temps normal il fait tourner les vues compilées dans le plugin (src/ecrans).
//
// Mode test, pour ne plus redémarrer FM27 à chaque essai : si le fichier
// BepInEx\config\fmimmersion-ecrans\ArchivixEcrans.dll existe, il est lu en mémoire (le fichier n'est pas verrouillé)
// et ses vues remplacent celles du plugin ; il est relu dès qu'il change. Dans le même dossier, toucher le fichier
// « capture.demande » fait écrire « capture.png » : une image de la fenêtre du jeu, pour voir le résultat à distance.
// Sans ce dossier, rien de tout cela ne tourne. Erreurs : retour aux vues du plugin.
public class Ecrans : MonoBehaviour
{
    public Ecrans(IntPtr p) : base(p) { }

    /// <summary>La table de l'Effectif couvre-t-elle l'écran du jeu ? (La pastille du Temps ne se pose alors pas.)</summary>
    internal static bool EffectifCovering;

    static string Dir => Path.Combine(BepInEx.Paths.ConfigPath, "fmimmersion-ecrans");

    Action _tick = Vues.Tick, _stop = Vues.Stop;
    bool _dev;
    DateTime _stamp, _asked;
    float _checkAt, _shotAt = -1f;
    int _errors, _loads;

    void Update()
    {
        try
        {
            if (Time.unscaledTime >= _checkAt) { _checkAt = Time.unscaledTime + 1f; Watch(); }
            if (_shotAt > 0f && Time.unscaledTime >= _shotAt) { _shotAt = -1f; Shot(); }
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Écrans : surveillance impossible ({e.GetType().Name} {e.Message})."); _checkAt = Time.unscaledTime + 10f; }
        try { _tick(); }
        catch (Exception e)
        {
            _errors++;
            if (_errors <= 3) Plugin.Log.LogWarning($"Écrans : erreur {_errors} ({(e.InnerException ?? e)}).");
            if (_dev && _errors >= 10) { Plugin.Log.LogError("Écrans : trop d'erreurs dans les vues de test, retour à celles du plugin."); BuiltIn(); }
        }
    }

    void BuiltIn()
    {
        try { _stop(); } catch { }
        _tick = Vues.Tick; _stop = Vues.Stop; _dev = false; _errors = 0;
    }

    void Watch()
    {
        var dir = Dir;
        if (!Directory.Exists(dir)) { if (_dev) BuiltIn(); return; }
        var dll = Path.Combine(dir, "ArchivixEcrans.dll");
        if (!File.Exists(dll)) { if (_dev) { BuiltIn(); Plugin.Log.LogInfo("Écrans : vues de test retirées, celles du plugin reprennent."); } }
        else
        {
            var stamp = File.GetLastWriteTimeUtc(dll);
            if (stamp != _stamp)
            {
                _stamp = stamp;
                Load(dll);
            }
        }
        // 0.19.0 : « sonde.demande » (liste JSON de { path, item, prop }, { type } ou { q }) fait écrire « sonde.reponse.json »,
        // par la même sonde en lecture seule que l'API locale du plugin : pour trouver une donnée du jeu sans le relancer.
        var probe = Path.Combine(dir, "sonde.demande");
        if (File.Exists(probe))
        {
            var t = File.GetLastWriteTimeUtc(probe);
            if (t != _probed && !_probing)
            {
                _probed = t; _probing = true;
                System.Threading.Tasks.Task.Run(() => { try { Sonde(probe, Path.Combine(dir, "sonde.reponse.json")); } catch (Exception e) { Plugin.Log.LogWarning("Sonde : " + e.Message); } finally { _probing = false; } });
            }
        }
        var ask = Path.Combine(dir, "capture.demande");
        if (File.Exists(ask))
        {
            var t = File.GetLastWriteTimeUtc(ask);
            if (t != _asked) { _asked = t; _shotAt = Time.unscaledTime + 0.3f; }
        }
    }

    DateTime _probed;
    volatile bool _probing;

    static void Sonde(string askFile, string answerFile)
    {
        var opts = new System.Text.Json.JsonSerializerOptions { WriteIndented = true };
        var answers = new System.Collections.Generic.List<object>();
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(askFile));
        foreach (var e in doc.RootElement.EnumerateArray().Take(200))
        {
            string? S(string k) => e.TryGetProperty(k, out var v) && v.ValueKind == System.Text.Json.JsonValueKind.String ? v.GetString() : null;
            object answer;
            try
            {
                if (S("type") is { } type) answer = Probe.RefProps(type);
                else if (S("q") is { } q) answer = Probe.Properties(q);
                else if (TacticsScreen.IsOpen() != false) answer = new { error = "Écran Tactique ouvert (ou état inconnu) : sonde refusée" };
                else
                {
                    int? item = e.TryGetProperty("item", out var it) && it.ValueKind == System.Text.Json.JsonValueKind.Number ? it.GetInt32() : null;
                    answer = Probe.Path(S("path") ?? "game.GameCurrentManagerClubTeam", item, S("prop"));
                }
            }
            catch (Exception ex) { answer = new { error = ex.Message }; }
            answers.Add(new { ask = e.Clone(), answer });
        }
        File.WriteAllText(answerFile, System.Text.Json.JsonSerializer.Serialize(answers, opts));
        Plugin.Log.LogInfo($"Écrans : sonde, {answers.Count} réponse(s) (sonde.reponse.json).");
    }

    void Load(string dll)
    {
        try
        {
            var bytes = File.ReadAllBytes(dll);
            var asm = new Ctx().LoadFromStream(new MemoryStream(bytes));
            var vues = asm.GetType("Archivix.Vues") ?? throw new InvalidOperationException("Archivix.Vues absent");
            var tick = (Action)Delegate.CreateDelegate(typeof(Action), vues.GetMethod("Tick", BindingFlags.Public | BindingFlags.Static)!);
            var stop = (Action)Delegate.CreateDelegate(typeof(Action), vues.GetMethod("Stop", BindingFlags.Public | BindingFlags.Static)!);
            try { _stop(); } catch { }
            _tick = tick; _stop = stop; _dev = true; _errors = 0; _loads++;
            _shotAt = Time.unscaledTime + 2f;
            Plugin.Log.LogInfo($"Écrans : vues de test chargées (n° {_loads}, {bytes.Length} octets).");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Écrans : chargement des vues de test impossible ({(e.InnerException ?? e)})."); }
    }

    // Image de la fenêtre du jeu, écrite à côté des vues de test. Par réflexion : le module de capture n'est pas une
    // dépendance du plugin.
    void Shot()
    {
        try
        {
            var asm = AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => a.GetName().Name == "UnityEngine.ScreenCaptureModule") ?? Assembly.Load("UnityEngine.ScreenCaptureModule");
            var type = asm.GetType("UnityEngine.ScreenCapture") ?? throw new InvalidOperationException("ScreenCapture absent");
            var m = type.GetMethods(BindingFlags.Public | BindingFlags.Static).First(x => x.Name == "CaptureScreenshot" && x.GetParameters().Length == 1);
            m.Invoke(null, new object[] { Path.Combine(Dir, "capture.png") });
            Plugin.Log.LogInfo("Écrans : capture demandée (capture.png).");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Écrans : capture impossible ({(e.InnerException ?? e).Message})."); }
    }

    /// <summary>Contexte de chargement des vues de test : leurs dépendances sont les assemblages déjà chargés (le plugin, l'interop).</summary>
    sealed class Ctx : AssemblyLoadContext
    {
        public Ctx() : base("fmimmersion-ecrans") { }

        protected override Assembly? Load(AssemblyName name)
            => AppDomain.CurrentDomain.GetAssemblies().FirstOrDefault(a => !a.IsDynamic && a.GetName().Name == name.Name && name.Name != "ArchivixEcrans");
    }
}
