using System;
using System.Text.Json;

namespace Archivix;

// Les vues du skin posées sur les écrans de FM27 (accueil, Effectif, Recrutement, Tactiques). Ce dossier est compilé dans le
// plugin, et aussi à part (ecrans/ArchivixEcrans.csproj) pour le rechargement à chaud en test : Ecrans.cs charge alors
// cette copie sans redémarrer le jeu. Règle du dossier : aucune classe Unity injectée (pas de MonoBehaviour), et les
// blocs de données des vues sont lus ici, dans le texte du fichier, pour qu'un nouveau champ se recharge aussi.
public static class Vues
{
    static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };
    static readonly Recrue _recrue = new();
    static readonly Accueil _accueil = new();
    static readonly Effectif _effectif = new();
    static readonly Tactique _tactique = new();
    static TodayData? _for;
    static VuesData? _essai;
    static DateTime _essaiAt = DateTime.MinValue;
    static int _tick;

    /// <summary>Les blocs des vues, relus à chaque nouveau fichier de l'appli.</summary>
    internal static VuesData? Data;

    public static void Tick()
    {
        var today = TodayWindow.Current;
        // Circuit d'essai local (0.21.0) : si « essai-aujourdhui.json » est posé dans le dossier de test, ses blocs passent
        // avant ceux de l'appli. Sert à essayer un calcul de l'appli sans publier de version ; le retirer rend la main.
        if (++_tick % 60 == 0 || _tick == 1)
        {
            try
            {
                var f = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "fmimmersion-ecrans", "essai-aujourdhui.json");
                var at = System.IO.File.Exists(f) ? System.IO.File.GetLastWriteTimeUtc(f) : DateTime.MinValue;
                if (at != _essaiAt)
                {
                    _essaiAt = at;
                    _essai = null;
                    if (at != DateTime.MinValue)
                    {
                        _essai = JsonSerializer.Deserialize<VuesData>(System.IO.File.ReadAllText(f), Opts);
                        _essai?.Recruit?.Trim();
                        _essai?.Effectif?.Trim();
                        _essai?.Tactic?.Trim();
                        Plugin.Log.LogInfo("Vues : blocs d'essai chargés (essai-aujourdhui.json).");
                    }
                    _for = null;
                }
            }
            catch (Exception e) { _essai = null; Plugin.Log.LogWarning($"Vues : fichier d'essai illisible ({e.GetType().Name} {e.Message})."); }
        }
        if (!ReferenceEquals(today, _for) || (_essai != null && !ReferenceEquals(Data, _essai)))
        {
            _for = today;
            Data = null;
            if (_essai != null) Data = _essai;
            else if (today != null && today.Raw.Length > 0)
            {
                try
                {
                    Data = JsonSerializer.Deserialize<VuesData>(today.Raw, Opts);
                    Data?.Recruit?.Trim();
                    Data?.Effectif?.Trim();
                    Data?.Tactic?.Trim();
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Vues : blocs illisibles ({e.GetType().Name} {e.Message})."); }
            }
        }
        // Essai local : « ouvre.demande » (nom d'un bouton du menu du jeu, puis la méthode de clic) ouvre cet écran,
        // pour regarder une vue sans que le joueur ait à cliquer. Seulement dans le dossier de test.
        if (_tick % 30 == 0)
        {
            try
            {
                var f = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "fmimmersion-ecrans", "ouvre.demande");
                if (System.IO.File.Exists(f))
                {
                    var ask = System.IO.File.ReadAllText(f).Trim().Split(',');
                    System.IO.File.Delete(f);
                    var root = GameUi.Root();
                    var title = root == null ? null : GameUi.Child(root, "MenuTitle");
                    var group = title == null ? null : GameUi.Find(title, "ManagingClubButtons", 0);
                    var holder = group == null ? null : GameUi.Child(group, ask[0]);
                    var target = holder == null ? null : GameUi.Find(holder, "buttons-button-navigation-default", 0) ?? holder;
                    if (target == null) Plugin.Log.LogWarning($"Vues : bouton {ask[0]} introuvable.");
                    else { Click.Send(target, ask.Length > 1 && int.TryParse(ask[1], out var m) ? m : 0); Plugin.Log.LogInfo($"Vues : clic d'essai sur {ask[0]}."); }
                }
            }
            catch (Exception e) { Plugin.Log.LogWarning($"Vues : ouverture d'essai impossible ({(e.InnerException ?? e).GetType().Name} {(e.InnerException ?? e).Message})."); }
        }
        if (_tick % 30 == 15) Fuite.Poll();
        _recrue.Frame();
        _accueil.Frame();
        _effectif.Frame();
        _tactique.Frame();
    }

    public static void Stop()
    {
        _recrue.Stop();
        _accueil.Stop();
        _effectif.Stop();
        _tactique.Stop();
    }
}

sealed class VuesData
{
    public RecruitData? Recruit { get; init; }
    public EffectifData? Effectif { get; init; }
    public TacticData? Tactic { get; init; }
}
