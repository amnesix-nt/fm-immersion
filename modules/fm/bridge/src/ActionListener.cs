using DateTime = System.DateTime;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace Archivix;

// 0.7.0 : écoute des actions du joueur dans FM27 (réglage EcouteActions, coupé par défaut). Outil d'étude, sans effet
// sur la partie : chaque événement que l'interface envoie au jeu (choisir un titulaire, changer l'entraînement individuel
// d'un joueur, etc.) est noté dans `archivix-actions.jsonl` avec son nom, sa cible et le détail de son paquet. C'est ce
// relevé qui dira comment poser le onze de départ et les entraînements individuels depuis FM Immersion, comme la semaine
// d'équipe (TrainingPlacer). Même principe que la capture de L'Adjoint 27 (Phase10Capture.cs, MIT).
// Seul crochet du plugin : EventSubsystem.SendEvent, en lecture. Jamais OpenChannel, UpdateChannelData, SetData ni
// CloseChannel (L'Adjoint 27 : plantage au lancement).
static class ActionListener
{
    public const string File_ = "archivix-actions.jsonl";
    const int MaxLines = 3000, MaxItems = 40, MaxDepth = 5;
    static int _lines;
    static readonly ConcurrentQueue<string> Pending = new();
    static readonly Dictionary<string, DateTime> LastById = new();
    static Type? _toPlugin;
    static MethodInfo? _tryCast;

    internal static void Start()
    {
        try
        {
            var events = TrainingPlacer.FindType("EventSubsystem", "SI.")
                ?? TrainingPlacer.FindType("EventSubsystem", "FM.");
            _toPlugin = TrainingPlacer.FindType("EventToPlugin", "SI.") ?? TrainingPlacer.FindType("EventToPlugin", "FM.");
            var send = events?.GetMethods(BindingFlags.Public | BindingFlags.Instance)
                .FirstOrDefault(m => m.Name == "SendEvent" && m.GetParameters().Length == 1);
            if (send == null || _toPlugin == null)
            {
                Plugin.Log.LogWarning("Écoute des actions : EventSubsystem.SendEvent introuvable, écoute coupée.");
                return;
            }
            _tryCast = typeof(Il2CppObjectBase).GetMethod("TryCast")!.MakeGenericMethod(_toPlugin);
            new Harmony("fr.archivix.bridge.actions").Patch(send, prefix: new HarmonyMethod(typeof(ActionListener), nameof(OnSend)));
            new Thread(Writer) { IsBackground = true, Name = "ArchivixActions" }.Start();
            WriteEventNames();
            Plugin.Log.LogInfo($"Écoute des actions : relevé dans {File_} ({MaxLines} lignes au plus par lancement).");
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Écoute des actions impossible ({e.Message})."); }
    }

    static void OnSend(Il2CppObjectBase __0)
    {
        if (_lines >= MaxLines || __0 == null) return;
        try
        {
            var ev = _tryCast!.Invoke(__0, null);
            if (ev == null) return;
            var id = _toPlugin!.GetProperty("ID")?.GetValue(ev);
            var name = id?.ToString() ?? "?";
            uint raw = 0;
            try { raw = Convert.ToUInt32(id); } catch { }
            // Événements répétés en boucle (horloge, survol) : un seul relevé par seconde et par identifiant.
            var now = DateTime.UtcNow;
            if (LastById.TryGetValue(name, out var last) && now - last < TimeSpan.FromSeconds(1)) return;
            LastById[name] = now;
            var target = _toPlugin.GetProperty("Target")?.GetValue(ev) as Il2CppSystem.Object;
            var data = _toPlugin.GetProperty("DataToSend")?.GetValue(ev) as TypedValue;
            var line = new Dictionary<string, object?>
            {
                ["at"] = now.ToString("o"),
                ["event"] = name,
                ["id"] = raw,
                ["target"] = target == null ? null : Describe(target),
                ["data"] = data == null || data.IsNull ? null : Dump(data, 0),
            };
            _lines++;
            Pending.Enqueue(JsonSerializer.Serialize(line));
        }
        catch { }
    }

    // 0.7.1 : liste de tous les événements que l'interface peut envoyer au jeu (nom = numéro), lue dans l'énumération
    // InteropEventIDs du jeu. Lecture seule. Sert à retrouver ceux du onze et de l'entraînement individuel.
    public const string EventsFile = "archivix-evenements.txt";
    static void WriteEventNames()
    {
        try
        {
            var en = TrainingPlacer.FindType("InteropEventIDs", "FM.");
            if (en == null || !en.IsEnum) return;
            var sb = new StringBuilder();
            foreach (var n in Enum.GetNames(en)) sb.Append(n).Append(" = ").Append(Convert.ToUInt64(Enum.Parse(en, n))).Append('\n');
            File.WriteAllText(Path.Combine(Plugin.DataDir, EventsFile), sb.ToString(), new UTF8Encoding(false));
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Écoute des actions : liste des événements impossible ({e.Message})."); }
    }

    static object? Describe(Il2CppSystem.Object o)
    {
        string? type = null, reference = null;
        try { type = o.GetIl2CppType().FullName; } catch { }
        try { reference = o.TryCast<InteropReference>()?.ID.GetInfo()?.Name; } catch { }
        return new { type, reference, text = Safe(() => o.ToString()) };
    }

    static object? Dump(TypedValue v, int depth)
    {
        if (v == null || v.IsNull) return null;
        Il2CppSystem.Object? o = null;
        try { o = v.TryCast<ReferenceTypedValue>()?.Value; } catch { }
        if (o == null) return new { type = Safe(() => v.GetIl2CppType().Name), value = Safe(() => v.AsString()) };
        if (depth >= MaxDepth) return Describe(o);
        var rec = o.TryCast<Record>();
        if (rec != null)
        {
            var d = new Dictionary<string, object?>();
            foreach (var kv in rec) d[Name(kv.Key)] = kv.Value == null ? null : Dump(kv.Value, depth + 1);
            return d;
        }
        var list = o.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        if (list != null)
        {
            var l = new List<object?>();
            foreach (var item in list) { if (l.Count >= MaxItems) { l.Add("…"); break; } l.Add(item == null ? null : Dump(item, depth + 1)); }
            return l;
        }
        return Describe(o);
    }

    static string Name(uint id)
    {
        var n = Safe(() => PropertyIdentifierSet.Instance.GetInfo(id)?.Name);
        return string.IsNullOrEmpty(n) ? id.ToString() : $"{n} ({id})";
    }

    static string? Safe(Func<string?> f) { try { return f(); } catch { return null; } }

    static void Writer()
    {
        var path = Path.Combine(Plugin.DataDir, File_);
        while (true)
        {
            Thread.Sleep(2_000);
            if (Pending.IsEmpty) continue;
            var sb = new StringBuilder();
            while (Pending.TryDequeue(out var l)) sb.Append(l).Append('\n');
            try { File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false)); }
            catch (Exception e) { Plugin.Log.LogWarning($"Écoute des actions : écriture impossible ({e.Message})."); }
        }
    }
}
