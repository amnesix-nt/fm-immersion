using System;
using System.Text.Json;

namespace Archivix;

// Les vues du skin posées sur les écrans de FM27 (accueil, Effectif, Recrutement). Ce dossier est compilé dans le
// plugin, et aussi à part (ecrans/ArchivixEcrans.csproj) pour le rechargement à chaud en test : Ecrans.cs charge alors
// cette copie sans redémarrer le jeu. Règle du dossier : aucune classe Unity injectée (pas de MonoBehaviour), et les
// blocs de données des vues sont lus ici, dans le texte du fichier, pour qu'un nouveau champ se recharge aussi.
public static class Vues
{
    static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };
    static readonly Recrue _recrue = new();
    static readonly Accueil _accueil = new();
    static readonly Effectif _effectif = new();
    static TodayData? _for;

    /// <summary>Les blocs des vues, relus à chaque nouveau fichier de l'appli.</summary>
    internal static VuesData? Data;

    public static void Tick()
    {
        var today = TodayWindow.Current;
        if (!ReferenceEquals(today, _for))
        {
            _for = today;
            Data = null;
            if (today != null && today.Raw.Length > 0)
            {
                try
                {
                    Data = JsonSerializer.Deserialize<VuesData>(today.Raw, Opts);
                    Data?.Recruit?.Trim();
                    Data?.Effectif?.Trim();
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Vues : blocs illisibles ({e.GetType().Name} {e.Message})."); }
            }
        }
        _recrue.Frame();
        _accueil.Frame();
        _effectif.Frame();
    }

    public static void Stop()
    {
        _recrue.Stop();
        _accueil.Stop();
        _effectif.Stop();
    }
}

sealed class VuesData
{
    public RecruitData? Recruit { get; init; }
    public EffectifData? Effectif { get; init; }
}
