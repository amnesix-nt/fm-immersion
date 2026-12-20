using DateTime = System.DateTime;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Il2CppInterop.Runtime.InteropTypes;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace Archivix;

// 0.7.0 : pose dans FM27 de la semaine d'entraînement d'équipe préparée par FM Immersion, sur clic du joueur.
//
// FM Immersion écrit le programme dans le dossier `schedules` du jeu (fichier .fmf, voir fm_schedule.rs), puis dépose
// `fmimmersion-entrainement.json` (format `fmi-entrainement/1` : key, schedule, monday) dans le dossier du plugin.
// Le plugin fait alors ce que fait le joueur dans l'écran Entraînement :
//   1. import du fichier dans les « Programmes personnalisés » (événement d'import envoyé à l'application, avec la
//      ligne du fichier prise dans la liste des modules complémentaires de type SCHEDULE_TYPE_HANDLER) ;
//   2. assignation du programme à la semaine du lundi demandé dans le calendrier d'entraînement de l'équipe première
//      (événement d'assignation envoyé au calendrier, avec la ligne du programme et l'état « contrôle humain accepté »
//      pour éviter la fenêtre de responsabilité de l'entraînement) ;
//   3. relecture de la semaine en cours (`TeamTraining/CurrentWeekTraining`) pour dire au joueur ce qui a changé.
// Réponse dans `fmimmersion-entrainement-reponse.json` (`fmi-entrainement-reponse/1`). Rien d'autre n'est envoyé au
// jeu ; le programme ne reste dans la partie que si le joueur sauvegarde.
//
// Méthode : celle de L'Adjoint 27 (alexjvsoftware, MIT, https://github.com/alexjvsoftware/L-Adjoint-27, fichiers
// Explorer/Phase10Apply.cs et TrainingControlOverride.cs), réécrite ici. Ce qui en vient : les identifiants des deux
// événements, les clés (hachées) des paquets et le contournement de la fenêtre de responsabilité. Le reste passe par
// nos propres requêtes à contexte (calendrier lu par `TrainingCalendar{team=@team}`, comme validé le 17/11/2026).
// Les types du jeu qui ne sont pas dans nos modèles de compilation (date de jeu, sous-système d'événements, paquet
// dynamique) sont pris par réflexion : un changement du jeu donne un message d'erreur, jamais un plantage au lancement.
static class TrainingPlacer
{
    public const string RequestFile = "fmimmersion-entrainement.json";
    public const string AnswerFile = "fmimmersion-entrainement-reponse.json";

    const uint ImportEvent = 1330932841u, AssignEvent = 1632595570u;
    // Ligne de la liste des modules complémentaires (fichier du dossier schedules).
    const uint KFileName = 1818715758u, KFolder = 1718052462u, KTitle = 1851878758u;
    // Paquet d'import.
    const uint EType = 825241632u, ETeam = 1415930221u, EShortlist = 809794151u, EIndex = 1883858041u,
        ETacticInfo = 1835095914u, ETacticsSlot = 1517171530u, ESlot = 1634560109u, EPlayer = 1886157170u,
        ESelected = 1936487524u;
    // Ligne de la liste des programmes du calendrier, puis paquet d'assignation.
    const uint WName = 1851878757u, WFlag = 1682912877u, WEventData = 1702257780u, WDate = 1131498817u, WControl = 1832409396u;
    // Arbre du menu des catégories de programmes : la catégorie « Programmes personnalisés » a le type 7.
    const uint CChild = 1383036740u, CId = 1903577654u, CType = 1886680684u, CNext = 876950356u;
    // Contrôle de l'entraînement : « oui, pour toutes les séances », sans préparateur désigné.
    const uint HumanControlled = 1986096245u, HumanControlledAlt = 1215644527u, StaffRef = 1313885274u;
    const int NoStaff = -8388609;

    const int AskMs = 8000;
    static readonly Il2CppSystem.Object Owner = new();

    internal sealed record Request(string Key, string Schedule, DateTime Monday);

    // --- Surveillance du fichier de demande ---

    internal static void StartWatcher()
    {
        new Thread(() =>
        {
            string? lastText = null;
            while (true)
            {
                Thread.Sleep(5_000);
                try
                {
                    var path = Path.Combine(Plugin.DataDir, RequestFile);
                    var text = File.Exists(path) ? File.ReadAllText(path) : null;
                    if (text == null) { lastText = null; continue; }
                    if (text == lastText) continue;
                    var req = Parse(text);
                    if (req == null) { lastText = text; Answer(null, "error", "lecture", "demande illisible"); continue; }
                    if (AlreadyDone(req.Key)) { lastText = text; continue; }
                    // Jamais pendant un match ni pendant une lecture complète : on retente au tour suivant.
                    if (Plugin.InMatch || Plugin.Reading || FmBindingReader.DuringMatch() == true) continue;
                    var date = FmBindingReader.CurrentDate();
                    if (date == null) continue;   // pas de partie chargée : la demande attend
                    lastText = text;
                    Place(req, DateTime.ParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture));
                }
                catch (Exception e) { Plugin.Log.LogWarning($"Entraînement : {e.Message}"); }
            }
        }) { IsBackground = true, Name = "ArchivixEntrainement" }.Start();
    }

    internal static Request? Parse(string text)
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            var r = doc.RootElement;
            if (r.GetProperty("format").GetString() != "fmi-entrainement/1") return null;
            var key = r.GetProperty("key").GetString();
            var schedule = r.GetProperty("schedule").GetString();
            var monday = r.GetProperty("monday").GetString();
            if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(schedule) || schedule.Length > 60) return null;
            if (!DateTime.TryParseExact(monday, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var m)) return null;
            if (m.DayOfWeek != DayOfWeek.Monday) return null;
            return new Request(key, schedule.Trim(), m);
        }
        catch { return null; }
    }

    static bool AlreadyDone(string key)
    {
        try
        {
            var path = Path.Combine(Plugin.DataDir, AnswerFile);
            if (!File.Exists(path)) return false;
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var r = doc.RootElement;
            return r.GetProperty("key").GetString() == key && r.GetProperty("status").GetString() is "ok" or "error";
        }
        catch { return false; }
    }

    static void Answer(Request? req, string status, string step, string message, string[]? before = null, string[]? after = null)
    {
        try
        {
            var o = new Dictionary<string, object?>
            {
                ["format"] = "fmi-entrainement-reponse/1",
                ["key"] = req?.Key,
                ["schedule"] = req?.Schedule,
                ["monday"] = req?.Monday.ToString("yyyy-MM-dd"),
                ["status"] = status,
                ["step"] = step,
                ["message"] = message,
                ["weekBefore"] = before,
                ["weekAfter"] = after,
                ["plugin"] = Plugin.Version,
                ["at"] = DateTime.UtcNow.ToString("o"),
            };
            var path = Path.Combine(Plugin.DataDir, AnswerFile);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(o, new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            File.Move(tmp, path, true);
            var line = $"Entraînement : {status} ({step}) {message}";
            if (status == "error") Plugin.Log.LogWarning(line); else Plugin.Log.LogInfo(line);
        }
        catch (Exception e) { Plugin.Log.LogWarning($"Entraînement : réponse impossible à écrire ({e.Message})."); }
    }

    // --- Pose ---

    static void Place(Request req, DateTime gameDate)
    {
        var thisMonday = gameDate.Date.AddDays(-(((int)gameDate.DayOfWeek + 6) % 7));
        if (req.Monday < thisMonday || req.Monday > thisMonday.AddDays(14))
        {
            Answer(req, "error", "semaine", $"semaine du {req.Monday:dd/MM} hors de portée (date de jeu {gameDate:dd/MM/yyyy})");
            return;
        }
        string step = "équipe";
        try
        {
            Answer(req, "pending", step, "lecture de l'équipe");
            var before = req.Monday == thisMonday ? FmBindingReader.CurrentWeekTraining() : null;
            var team = Ask(GameRoot, "GameCurrentManagerClubTeam") ?? throw new Failure("équipe du manager illisible");
            var human = Ask(GameRoot, "GameCurrentManager") ?? throw new Failure("manager illisible");
            var date = GameDateValue(req.Monday);

            step = "calendrier";
            var calendar = Ask(() => human, "TrainingCalendar", new[] { ("team", (Func<TypedValue?>)(() => team)) })
                ?? throw new Failure("calendrier d'entraînement illisible");
            var category = FindCustomCategory(Ask(() => calendar, "TrainingScheduleCategoryDropdown", Ctx(("Date", date))))
                ?? throw new Failure("catégorie « Programmes personnalisés » introuvable");
            var ctx = Ctx(("TrainingScheduleCategory", category), ("Date", date));

            // Programme déjà importé (même nom) : on passe directement à l'assignation.
            var row = FindSchedule(Ask(() => calendar, "TrainingSchedules", ctx), req.Schedule, out _);
            if (row == null)
            {
                step = "import";
                Answer(req, "pending", step, "import du programme");
                Import(req, team);
                for (int i = 0; i < 10 && row == null; i++)
                {
                    Thread.Sleep(1_500);
                    row = FindSchedule(Ask(() => calendar, "TrainingSchedules", ctx), req.Schedule, out _);
                }
                if (row == null)
                {
                    FindSchedule(Ask(() => calendar, "TrainingSchedules", ctx), req.Schedule, out var seen);
                    throw new Failure("programme importé mais absent de la liste du calendrier (vus : " + seen + ")");
                }
            }

            step = "assignation";
            Answer(req, "pending", step, "assignation à la semaine");
            var control = Ask(() => calendar, "GeneralTrainingHumanControlled", ctx) ?? throw new Failure("contrôle de l'entraînement illisible");
            var controlNote = OnMain(() => AcceptControl(control));
            OnMain(() =>
            {
                var wrapper = NewRecord(dynamic: true);
                wrapper[WDate] = date;
                wrapper[WEventData] = row;
                wrapper[WControl] = control;
                Send(calendar, AssignEvent, Wrap(wrapper));
                return 0;
            });

            step = "vérification";
            string[]? after = null;
            if (before != null)
            {
                for (int i = 0; i < 6; i++)
                {
                    Thread.Sleep(2_000);
                    after = FmBindingReader.CurrentWeekTraining();
                    if (after != null && !after.SequenceEqual(before)) break;
                }
            }
            var changed = before != null && after != null && !after.SequenceEqual(before);
            var msg = before == null
                ? "programme assigné à la semaine suivante (vérifiable dans Entraînement > Calendrier)"
                : changed ? "programme posé sur la semaine en cours" : "programme envoyé, semaine en cours inchangée à la relecture";
            Answer(req, "ok", step, msg + " ; " + controlNote + ". Sauvegarde la partie pour le garder.", before, after);
        }
        catch (Failure f) { Answer(req, "error", step, f.Message); }
        catch (Exception e) { Answer(req, "error", step, $"{e.GetType().Name} : {e.Message}"); }
    }

    sealed class Failure : Exception { public Failure(string m) : base(m) { } }

    static void Import(Request req, TypedValue team)
    {
        var app = AppValue() ?? throw new Failure("référence de l'application introuvable");
        var method = Ask(() => app, "DefaultAddOnSaveMethod") ?? throw new Failure("méthode de chargement illisible");
        var list = Ask(() => app, "AddOnsList", new[]
            {
                ("SelectedSaveMethod", (Func<TypedValue?>)(() => method)),
                ("AddOnType", () => TypedValue.Create("SCHEDULE_TYPE_HANDLER")),   // créée sur le thread principal
            })
            ?? throw new Failure("liste des programmes du dossier schedules illisible (ouvre une fois Entraînement > Programmes, puis réessaie)");
        OnMain(() =>
        {
            Record? found = null;
            var names = new List<string>();
            foreach (var item in Items(list))
            {
                var rec = AsRecord(item);
                if (rec == null || !rec.ContainsKey(KFileName) || !rec.ContainsKey(KFolder)) continue;
                var file = rec[KFileName].AsString() ?? "";
                var folder = rec[KFolder].AsString() ?? "";
                var stem = Stem(file);
                names.Add(stem);
                if (folder.IndexOf("schedules", StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (!string.Equals(stem, req.Schedule, StringComparison.OrdinalIgnoreCase)) continue;
                found = rec;
                break;
            }
            if (found == null)
                throw new Failure($"fichier « {req.Schedule}.fmf » absent du dossier schedules vu par le jeu ({names.Count} fichiers : {string.Join(", ", names.Take(8))})");
            var e = NewRecord(dynamic: true);
            e[EType] = TypedValue.Create(0);
            e[ETeam] = team;
            e[EShortlist] = TypedValue.Create("");
            e[EIndex] = TypedValue.Create(0);
            e[ETacticInfo] = TypedValue.Create(0);
            e[ETacticsSlot] = TypedValue.Create(-1);
            e[ESlot] = TypedValue.Create(-1);
            e[EPlayer] = TypedValue.Null;
            e[ESelected] = Clone(Wrap(found), 0);
            Send(app, ImportEvent, Wrap(e));
            return 0;
        });
    }

    // Ligne du programme `name` dans la liste du calendrier : son paquet EventData (copie), ou null.
    static TypedValue? FindSchedule(TypedValue? list, string name, out string seen)
    {
        string s = "";
        var r = list == null ? null : OnMain(() =>
        {
            var names = new List<string>();
            TypedValue? hit = null;
            var wanted = Normal(name);
            foreach (var item in Items(list))
            {
                var rec = AsRecord(item);
                if (rec == null || !rec.ContainsKey(WName)) continue;
                var n = rec[WName].AsString() ?? "";
                names.Add(n);
                if (hit != null || Normal(n) != wanted || !rec.ContainsKey(WEventData)) continue;
                if (rec.ContainsKey(WFlag) && rec[WFlag].AsString() is "False" or "false") continue;
                hit = Clone(rec[WEventData], 0);
            }
            s = names.Count + " : " + string.Join(", ", names.Take(10));
            return hit;
        });
        seen = s;
        return r;
    }

    // Le jeu retire les zéros de tête du nom affiché (« 04 » devient « 4 »).
    // Nom sans « .fmf » seulement : « FM Immersion - 13.11 » ne doit pas perdre « .11 ».
    static string Stem(string file) => Path.GetFileName(file) is var f && f.EndsWith(".fmf", StringComparison.OrdinalIgnoreCase) ? f[..^4] : Path.GetFileName(file);

    static string Normal(string n) => n.Trim().TrimStart('0').Trim().ToLowerInvariant();

    static TypedValue? FindCustomCategory(TypedValue? raw) => raw == null ? null : OnMain(() =>
    {
        var found = new List<TypedValue>();
        WalkCategories(raw, found, 0);
        return found.Count == 1 ? found[0] : null;
    });

    static void WalkCategories(TypedValue raw, List<TypedValue> found, int depth)
    {
        if (raw.IsNull || depth > 8 || found.Count > 4) return;
        var obj = Obj(raw);
        if (obj == null) return;
        var list = obj.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        if (list != null)
        {
            foreach (var item in list) if (item != null) WalkCategories(item, found, depth + 1);
            return;
        }
        var rec = obj.TryCast<Record>();
        if (rec == null) return;
        var inner = rec.ContainsKey(CChild) ? AsRecord(rec[CChild]) ?? rec : rec;
        if (inner.ContainsKey(CType) && inner.ContainsKey(CId) && inner[CType].AsString() == "7")
            found.Add(Clone(Wrap(inner), 0));
        if (rec.ContainsKey(CNext)) WalkCategories(rec[CNext], found, depth + 1);
    }

    // État « l'entraînement général est contrôlé par moi, pour toutes les séances » : sans lui, FM27 ouvre une fenêtre
    // par équipe et l'assignation reste sans effet. On ne pose jamais une clé absente : paquet inchangé si sa forme change.
    static string AcceptControl(TypedValue control)
    {
        var rec = AsRecord(control);
        if (rec == null) return "contrôle illisible";
        var note = "contrôle humain : clé inconnue";
        foreach (var k in new[] { HumanControlled, HumanControlledAlt })
        {
            if (!rec.ContainsKey(k)) continue;
            rec[k] = TypedValue.Create(true);
            note = "contrôle humain accepté";
        }
        if (rec.ContainsKey(StaffRef)) rec[StaffRef] = TypedValue.Create(NoStaff);
        return note;
    }

    // --- Requêtes au jeu (thread principal), copies profondes des réponses ---

    static TypedValue? GameRoot()
    {
        var r = TypedValue.GetReferenceTypedValue();
        r.SetValue(FM.UI.GameReference.GetInstance() ?? new FM.UI.GameReference());
        return r;
    }

    static (string, Func<TypedValue?>)[] Ctx(params (string Name, TypedValue? Value)[] items) =>
        items.Select(i => (i.Name, (Func<TypedValue?>)(() => i.Value))).ToArray();

    // Première valeur non nulle de `prop` sur `source`, avec contextes ; null si rien dans le délai.
    internal static TypedValue? Ask(Func<TypedValue?> source, string prop, (string Name, Func<TypedValue?> Value)[]? ctx = null, int timeoutMs = AskMs)
    {
        var tcs = new TaskCompletionSource<TypedValue?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Bindings.Key pending = default;
        Bindings.ValueChangedCallback? cb = null;
        bool bound = false;
        MainThread.Enqueue(() =>
        {
            try
            {
                var b = GameSubsystems.Get<BindingSubsystem>();
                var src = source();
                if (src == null || src.IsNull) { tcs.TrySetResult(null); return; }
                cb = (Action<Bindings.Key, TypedValue>)((k, v) =>
                {
                    if (v == null || v.IsNull || tcs.Task.IsCompleted) return;   // attendre une vraie valeur
                    var key = k;
                    MainThread.Enqueue(() => { try { b.Unbind(ref key, cb!); if (Plugin.CleanRequests && b.Exists(ref key)) b.Remove(ref key); } catch { } });
                    try { tcs.TrySetResult(Clone(v, 0)); } catch (Exception e) { tcs.TrySetException(e); }
                });
                var rb = BindingUtils.BuildRequest(b, src);
                foreach (var (name, value) in ctx ?? Array.Empty<(string, Func<TypedValue?>)>())
                {
                    var val = value();
                    if (val == null || val.IsNull) { tcs.TrySetResult(null); return; }
                    rb = rb.AddContext(Il2CppSystem.MemoryExtensions.AsSpan(name), val);
                }
                pending = rb.Bind(Il2CppSystem.MemoryExtensions.AsSpan(prop), Owner, cb);
                bound = true;
            }
            catch (Exception e) { tcs.TrySetException(e); }
        });
        try { if (tcs.Task.Wait(timeoutMs)) return tcs.Task.Result; }
        catch (AggregateException e) { throw e.InnerException ?? e; }
        MainThread.Enqueue(() =>
        {
            if (!bound || !tcs.TrySetResult(null)) return;
            var key = pending;
            try { var bs = GameSubsystems.Get<BindingSubsystem>(); bs.Unbind(ref key, cb!); if (Plugin.CleanRequests && bs.Exists(ref key)) bs.Remove(ref key); } catch { }
        });
        return null;
    }

    static T OnMain<T>(Func<T> f)
    {
        var t = MainThread.Run(f);
        try { return t.GetAwaiter().GetResult(); }
        catch (AggregateException e) { throw e.InnerException ?? e; }
    }

    // --- Valeurs et paquets ---

    static readonly MethodInfo? GetObj = typeof(TypedValue).GetMethods(BindingFlags.Public | BindingFlags.Instance)
        .FirstOrDefault(m => m.Name == "Get" && !m.IsGenericMethod && m.GetParameters().Length == 0);
    static readonly MethodInfo CreateOf = typeof(TypedValue).GetMethods(BindingFlags.Public | BindingFlags.Static)
        .First(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);

    // Objet porté par une valeur (liste, paquet, référence), ou null pour un nombre ou un texte.
    static Il2CppSystem.Object? Obj(TypedValue v)
    {
        if (v.IsNull) return null;
        var r = v.TryCast<ReferenceTypedValue>()?.Value;
        if (r != null) return r;
        try { return GetObj?.Invoke(v, null) as Il2CppSystem.Object; } catch { return null; }
    }

    static Record? AsRecord(TypedValue v) => Obj(v)?.TryCast<Record>();

    static IEnumerable<TypedValue> Items(TypedValue v)
    {
        var list = Obj(v)?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        if (list == null) yield break;
        foreach (var item in list) if (item != null) yield return item;
    }

    static TypedValue Wrap<T>(T value) => (TypedValue)CreateOf.MakeGenericMethod(typeof(T)).Invoke(null, new object?[] { value })!;
    static TypedValue Wrap(Record value) => Wrap<Record>(value);

    static Type? _dynamicType;
    static Record NewRecord(bool dynamic)
    {
        if (dynamic) _dynamicType ??= FindType("DynamicReference", "SI.");
        var o = Activator.CreateInstance(dynamic && _dynamicType != null ? _dynamicType : typeof(Record))!;
        return ((Il2CppObjectBase)o).TryCast<Record>() ?? throw new Failure("paquet du jeu impossible à créer");
    }

    // Copie profonde : les valeurs rendues par le jeu sont recyclées ; paquets et listes sont recréés.
    static TypedValue Clone(TypedValue v, int depth)
    {
        if (depth > 10) throw new Failure("paquet trop profond");
        var o = Obj(v);
        if (o != null)
        {
            var rec = o.TryCast<Record>();
            if (rec != null)
            {
                var copy = NewRecord(dynamic: o.GetIl2CppType().FullName?.EndsWith("DynamicReference") == true);
                foreach (var kv in rec) copy[kv.Key] = kv.Value == null ? TypedValue.Null : Clone(kv.Value, depth + 1);
                return Wrap(copy);
            }
            var list = o.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
            if (list != null)
            {
                var copy = new Il2CppSystem.Collections.Generic.List<TypedValue>();
                foreach (var item in list) copy.Add(item == null ? TypedValue.Null : Clone(item, depth + 1));
                return Wrap(copy);
            }
        }
        return TypedValue.CreateCopyFrom(v);
    }

    // Date de jeu FM (FM.GamePlugin.GameDate) du jour donné.
    static TypedValue GameDateValue(DateTime day)
    {
        var dateType = FindType("GameDate", "FM.GamePlugin") ?? throw new Failure("type de date du jeu introuvable");
        var sysDate = FindType("DateTime", "Il2CppSystem", exact: "Il2CppSystem.DateTime") ?? throw new Failure("Il2CppSystem.DateTime introuvable");
        var ctor = dateType.GetConstructors().FirstOrDefault(c => c.GetParameters() is { Length: 1 } p && p[0].ParameterType == sysDate)
            ?? throw new Failure("constructeur de date du jeu introuvable");
        // Objets du jeu : toujours créés sur le thread principal.
        return OnMain(() =>
        {
            var d = Activator.CreateInstance(sysDate, day.Year, day.Month, day.Day);
            var gd = ctor.Invoke(new[] { d });
            return (TypedValue)CreateOf.MakeGenericMethod(dateType).Invoke(null, new[] { gd })!;
        });
    }

    // Référence de l'application (cible de l'import et source de la liste des fichiers).
    static TypedValue? AppValue() => OnMain<TypedValue?>(() =>
    {
        var t = FindType("ApplicationReference", "FM.UI");
        if (t == null) return null;
        var inst = t.GetMethod("GetInstance", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes)?.Invoke(null, null)
            ?? Activator.CreateInstance(t);
        if (inst is not Il2CppSystem.Object o) return null;
        var r = TypedValue.GetReferenceTypedValue();
        r.SetValue(o);
        return r;
    });

    // Envoi d'un événement au jeu, comme le fait l'interface (GameInteropSubsystem.SendEvent).
    static void Send(TypedValue target, uint id, TypedValue data)
    {
        var to = Obj(target)?.TryCast<InteropReference>() ?? throw new Failure("cible de l'événement illisible");
        var giType = FindType("GameInteropSubsystem", "FM.GamePlugin") ?? throw new Failure("sous-système d'événements introuvable");
        var gi = typeof(GameSubsystems).GetMethod("Get")!.MakeGenericMethod(giType).Invoke(null, null)
            ?? throw new Failure("sous-système d'événements indisponible");
        var send = giType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "SendEvent" && m.GetParameters() is { Length: 3 } p && p[0].ParameterType == typeof(uint))
            ?? throw new Failure("SendEvent introuvable");
        send.Invoke(gi, new object[] { id, to, data });
    }

    static readonly Dictionary<string, Type?> Types = new();
    internal static Type? FindType(string name, string nsPrefix, string? exact = null)
    {
        var k = exact ?? nsPrefix + "|" + name;
        lock (Types)
        {
            if (Types.TryGetValue(k, out var t)) return t;
            t = AppDomain.CurrentDomain.GetAssemblies()
                .SelectMany(a => { try { return a.GetTypes(); } catch (ReflectionTypeLoadException e) { return e.Types.Where(x => x != null)!; } catch { return Array.Empty<Type>(); } })
                .FirstOrDefault(x => x != null && (exact != null ? x.FullName == exact : x.Name == name && (x.Namespace ?? "").StartsWith(nsPrefix, StringComparison.Ordinal)));
            Types[k] = t;
            return t;
        }
    }
}
