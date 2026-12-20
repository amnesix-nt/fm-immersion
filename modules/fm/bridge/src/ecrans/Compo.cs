using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace Archivix;

// Le onze et le banc du jeu, choisis depuis la page Tactiques (0.22.0). Le plugin lit la sélection de la tactique du
// club (PlayerFromTeamSelectionIndex, index 0 à 10 : le onze, 11 et plus : le banc) et, sur clic du joueur, envoie la
// commande que le jeu envoie lui-même quand on glisse un joueur sur un autre dans son planificateur
// (EventFmxSwapPlayers vers la référence de tactique, relevé dans archivix-actions.jsonl : 158 envois du 14 au
// 19/12/2026). Rien d'autre n'est écrit ; le joueur sauvegarde lui-même.
static class GameLineup
{
    internal enum Step { Idle, Loading, Ready, Sending, Failed }
    const uint SwapEvent = 21;                                   // EventFmxSwapPlayers
    const uint KDrag = 929121399u, KDrop = 944851554u, KExtra1 = 1769491558u, KExtra2 = 857762170u, KExtra3 = 877999731u;

    internal sealed class Man
    {
        public string Id = "";
        /// <summary>Nom donné par le jeu (pour un joueur que l'appli ne connaît pas).</summary>
        public string Name = "";
        /// <summary>Index dans la sélection du jeu : 0 à 10 le onze, 11 et plus le banc, -1 hors du groupe.</summary>
        public int Index = -1;
        public TypedValue? Person;
        /// <summary>Poste du onze (masque du jeu), pour un titulaire.</summary>
        public TypedValue? Mask;
    }

    internal static volatile int Rev;
    internal static Step State { get; private set; }
    /// <summary>Dernier message à montrer : « sent », « failed », « same » (rien n'a bougé), sinon vide.</summary>
    internal static string Note { get; private set; } = "";
    internal static List<Man> Xi { get; private set; } = new();
    internal static List<Man> Bench { get; private set; } = new();
    internal static List<Man> Others { get; private set; } = new();
    static TypedValue? _tactic;
    static volatile bool _busy;

    static void Set(Step s, string note) { State = s; Note = note; Rev++; if (s == Step.Ready) Keep(); }

    // La dernière sélection lue survit au rechargement des vues (essais sans redémarrage) : rangée dans le domaine, en
    // types simples, et reprise au chargement. Sinon chaque rechargement sur l'écran Tactiques la faisait perdre.
    const string Slot0 = "fmimmersion.compo";
    static object?[] Pack(Man m) => new object?[] { m.Id, m.Name, m.Index, m.Person, m.Mask };
    static Man Unpack(object?[] r) => new() { Id = (string)r[0]!, Name = (string)r[1]!, Index = (int)r[2]!, Person = r[3] as TypedValue, Mask = r[4] as TypedValue };
    static void Keep()
    {
        try { AppDomain.CurrentDomain.SetData(Slot0, new object?[] { _tactic, Xi.Select(Pack).ToArray(), Bench.Select(Pack).ToArray(), Others.Select(Pack).ToArray() }); } catch { }
    }
    static GameLineup()
    {
        try
        {
            if (AppDomain.CurrentDomain.GetData(Slot0) is not object?[] k || k[0] is not TypedValue t) return;
            _tactic = t;
            Xi = ((object?[][])k[1]!).Select(Unpack).ToList(); Bench = ((object?[][])k[2]!).Select(Unpack).ToList(); Others = ((object?[][])k[3]!).Select(Unpack).ToList();
            State = Step.Ready;
        }
        catch { }
    }

    static bool _stale = true;
    static float _next, _readAt;

    /// <summary>La page Tactiques est affichée : plus aucune lecture, la sélection sera relue en la quittant.</summary>
    internal static void OnPage() { _stale = true; }

    /// <summary>Hors de l'écran Tactiques : relit la sélection du jeu de temps en temps (lecture seule, en arrière-plan).
    /// Le jeu ne répond pas sur sa tactique tant que son écran Tactiques est ouvert, et les lectures faites à ce moment-là
    /// ont coïncidé avec des arrêts du jeu (voir TacticsScreen) : on lit avant, on garde, on relit après.</summary>
    internal static void Away()
    {
        var now = (Environment.TickCount64 / 1000f);
        if (now < _next || _busy || Plugin.InMatch) return;
        _next = now + (State == Step.Ready ? 3f : 1f);
        if (!(_stale || State == Step.Idle || State == Step.Failed || now - _readAt > 120f)) return;
        _busy = true;
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                if (TacticsScreen.IsOpen() != false || Plugin.InMatch) return;
                Read();
                _stale = false; _readAt = now;
                Set(Step.Ready, "");
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Compo : lecture impossible (" + (e.InnerException ?? e).Message.Split('\n')[0] + ").");
                if (State != Step.Ready) Set(Step.Failed, "failed");
                _next = (Environment.TickCount64 / 1000f) + 20f;
            }
            finally { _busy = false; }
        });
    }

    static void Read()
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var root = Main(Root);
        var team = Get(root, 4000, "GameCurrentManagerClubTeam") ?? throw new InvalidOperationException("équipe du club illisible");
        // La tactique du joueur est celle que l'équipe renvoie (Tactic{Boolean=true}, comme la lecture des instantanés) :
        // la référence construite à la main tombe sur une tactique par défaut, sans sélection. Elle ne sert que de secours.
        var tactic = Get(team, 4000, "Tactic", ("Boolean", () => TypedValue.Create(true))) ?? Main(() =>
        {
            var dr = Obj(team)?.TryCast<FM.UI.DatabaseRecordReference>() ?? throw new InvalidOperationException("équipe du club inattendue");
            var t = new FM.UI.TeamTacticReference();
            t.m_type = dr.Type;
            t.m_index = dr.m_index;
            t.m_is_full_tactic = true;
            t.SetCombinedIndexAndType(dr.CombinedIndexAndType);
            var r = TypedValue.GetReferenceTypedValue();
            r.SetValue(t);
            return r;
        });
        // Toutes les demandes d'une étape partent ensemble (une lecture à la file prenait plus de dix secondes).
        TypedValue? Mask(int n) => Get(tactic, 2000, "PositionFromTeamSelectionIndex", ("TeamSelectionIndex", () => TypedValue.Create(n)), ("InPossession", () => TypedValue.Create(true)));
        Man Slot(int n)
        {
            // Valeurs de contexte créées sur le thread du jeu, au moment de la demande (sinon recyclées).
            var person = Get(tactic, 2000, "PlayerFromTeamSelectionIndex", ("TeamSelectionIndex", () => TypedValue.Create(n)));
            // Poste vide du onze : on garde son masque, pour pouvoir y mettre quelqu'un.
            if (person == null) return new Man { Index = n, Mask = n < 11 ? Mask(n) : null };
            var parts = All(new Func<TypedValue?>[] { () => Get(person, 2000, "UniqueId"), () => Get(person, 2000, "Name"), () => n < 11 ? Mask(n) : null });
            return new Man { Index = n, Person = person, Id = Num(parts[0]), Name = Str(parts[1]), Mask = parts[2] };
        }
        Man[]? slots = null; List<Man>? rest = null;
        All(new Func<int>[]
        {
            () => { slots = All(Enumerable.Range(0, 24).Select(n => (Func<Man>)(() => Slot(n))).ToArray()); return 0; },
            () =>
            {
                var squad = Get(Get(team, 3000, "Club"), 3000, "Squad");
                if (squad == null) return 0;
                var people = Main(() => List(squad).Select(x => TypedValue.CreateCopyFrom(x)).ToList());
                rest = All(people.Select(p => (Func<Man>)(() =>
                {
                    var parts = All(new Func<TypedValue?>[] { () => Get(p, 2500, "UniqueId"), () => Get(p, 2500, "Name") });
                    return new Man { Id = Num(parts[0]), Person = p, Name = Str(parts[1]) };
                })).ToArray()).ToList();
                return 0;
            },
        });
        var xi = slots!.Take(11).ToList();
        var bench = slots!.Skip(11).Where(m => m.Id.Length > 0).ToList();
        var taken = new HashSet<string>(xi.Concat(bench).Select(m => m.Id));
        var others = (rest ?? new List<Man>()).Where(m => m.Id.Length > 0 && taken.Add(m.Id)).ToList();
        // Liste de l'effectif restée sans réponse : on garde les joueurs hors du groupe de la lecture d'avant.
        if (others.Count == 0) others = Others.Where(m => taken.Add(m.Id)).ToList();
        if (xi.Count(m => m.Id.Length > 0) == 0) throw new InvalidOperationException("le jeu ne donne pas la sélection");
        _tactic = tactic; Xi = xi; Bench = bench; Others = others;
        Plugin.Log.LogInfo($"Compo : sélection du jeu lue ({xi.Count(m => m.Id.Length > 0)} titulaires, {bench.Count} sur le banc, {others.Count} hors du groupe, {sw.ElapsedMilliseconds} ms).");
    }

    /// <summary>Met `incoming` à la place de `target` : la commande de glisser-déposer du jeu, puis relecture.</summary>
    internal static void Swap(Man incoming, Man target)
    {
        if (_busy || Plugin.InMatch || State != Step.Ready || _tactic == null || incoming.Person == null) return;
        if (target.Index < 0 || (target.Index < 11 ? target.Mask == null : target.Person == null)) return;
        var tactic = _tactic;
        _busy = true;
        Set(Step.Sending, "");
        System.Threading.Tasks.Task.Run(() =>
        {
            try
            {
                Main(() =>
                {
                    var data = NewRecord();
                    data[KDrag] = Side(KDrag, incoming, false);
                    data[KDrop] = Side(KDrop, target, target.Index < 11);
                    Send(tactic, SwapEvent, Wrap(data));
                    return 0;
                });
                Plugin.Log.LogInfo($"Compo : commande du jeu envoyée (joueur {incoming.Id}, index {incoming.Index}, à la place de l'index {target.Index}).");
                // Pas de relecture ici (écran Tactiques du jeu ouvert) : on applique l'échange à notre copie, la vraie
                // sélection est relue dès que le joueur quitte l'écran.
                Apply(incoming, target);
                Set(Step.Ready, "sent");
            }
            catch (Exception e) { Plugin.Log.LogWarning("Compo : changement impossible (" + (e.InnerException ?? e).Message.Split('\n')[0] + ")."); Set(Step.Ready, "failed"); }
            finally { _busy = false; }
        });
    }

    /// <summary>Nom du joueur dans le jeu, vide si inconnu.</summary>
    internal static string NameOf(string id) => (Xi.Find(m => m.Id == id) ?? Bench.Find(m => m.Id == id) ?? Others.Find(m => m.Id == id))?.Name ?? "";

    static void Apply(Man incoming, Man target)
    {
        var xi = Xi.ToList(); var bench = Bench.ToList(); var others = Others.ToList();
        var a = new Man { Id = incoming.Id, Name = incoming.Name, Person = incoming.Person, Index = target.Index, Mask = target.Mask };
        var b = new Man { Id = target.Id, Name = target.Name, Person = target.Person, Index = incoming.Index, Mask = incoming.Index is >= 0 and < 11 ? incoming.Mask : null };
        void Put(Man old, Man neu)
        {
            int k;
            if ((k = xi.IndexOf(old)) >= 0) xi.RemoveAt(k); else if ((k = bench.IndexOf(old)) >= 0) bench.RemoveAt(k); else others.Remove(old);
            if (neu.Person == null && neu.Index >= 11) return;
            if (neu.Index < 0) others.Insert(0, neu); else if (neu.Index < 11) xi.Add(neu); else bench.Add(neu);
        }
        Put(incoming, b); Put(target, a);
        Xi = xi.OrderBy(m => m.Index).ToList(); Bench = bench.OrderBy(m => m.Index).ToList(); Others = others;
        _stale = true;
        Keep();
    }

    // Un côté du glisser-déposer : un poste du onze (masque du poste, index) ou un joueur (référence, index ou -1).
    static TypedValue Side(uint key, Man m, bool slot)
    {
        var r = NewRecord();
        r[key] = slot ? m.Mask! : m.Person!;
        r[KExtra1] = TypedValue.Create(true);
        r[KExtra3] = slot ? TypedValue.Create(1) : TypedValue.Create(true);
        r[KExtra2] = TypedValue.Create(m.Index);
        return Wrap(r);
    }

    static readonly MethodInfo CreateOf = typeof(TypedValue).GetMethods(BindingFlags.Public | BindingFlags.Static)
        .First(m => m.Name == "Create" && m.IsGenericMethodDefinition && m.GetParameters().Length == 1);
    static TypedValue Wrap(Record value) => (TypedValue)CreateOf.MakeGenericMethod(typeof(Record)).Invoke(null, new object?[] { value })!;

    static Record NewRecord()
    {
        var type = TrainingPlacer.FindType("DynamicReference", "SI.") ?? typeof(Record);
        var o = Activator.CreateInstance(type)!;
        return ((Il2CppInterop.Runtime.InteropTypes.Il2CppObjectBase)o).TryCast<Record>() ?? throw new InvalidOperationException("paquet du jeu impossible à créer");
    }

    static void Send(TypedValue target, uint id, TypedValue data)
    {
        var to = Obj(target)?.TryCast<InteropReference>() ?? throw new InvalidOperationException("cible illisible");
        var giType = TrainingPlacer.FindType("GameInteropSubsystem", "FM.GamePlugin") ?? throw new InvalidOperationException("sous-système d'événements introuvable");
        var gi = typeof(GameSubsystems).GetMethod("Get")!.MakeGenericMethod(giType).Invoke(null, null) ?? throw new InvalidOperationException("sous-système d'événements indisponible");
        var send = giType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == "SendEvent" && m.GetParameters() is { Length: 3 } p && p[0].ParameterType == typeof(uint))
            ?? throw new InvalidOperationException("SendEvent introuvable");
        send.Invoke(gi, new object[] { id, to, data });
    }

    /// <summary>Lance les demandes ensemble, chacune sur son fil (elles attendent toutes le thread du jeu), et rend les réponses dans l'ordre.</summary>
    static T[] All<T>(Func<T>[] jobs)
    {
        var res = new T[jobs.Length];
        Exception? err = null;
        var threads = jobs.Select((job, k) => new System.Threading.Thread(() => { try { res[k] = job(); } catch (Exception e) { err = e; } }) { IsBackground = true }).ToArray();
        foreach (var t in threads) t.Start();
        foreach (var t in threads) t.Join();
        if (err != null) throw err;
        return res;
    }

    static TypedValue? Root() { var r = TypedValue.GetReferenceTypedValue(); r.SetValue(FM.UI.GameReference.GetInstance() ?? new FM.UI.GameReference()); return r; }
    static T Main<T>(Func<T> f) => MainThread.Run(f).GetAwaiter().GetResult();
    static TypedValue? Get(TypedValue? src, int ms, string prop, params (string, Func<TypedValue?>)[] ctx) =>
        src == null ? null : TrainingPlacer.Ask(() => src, prop, ctx, ms);
    static Il2CppSystem.Object? Obj(TypedValue v) => v.IsNull ? null : v.TryCast<ReferenceTypedValue>()?.Value;
    static List<TypedValue> List(TypedValue v)
    {
        var res = new List<TypedValue>();
        var l = Obj(v)?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        if (l != null) foreach (var x in l) if (x != null) res.Add(x);
        return res;
    }
    static string Str(TypedValue? v)
    {
        if (v == null) return "";
        try { return Main(() => v.IsNull ? "" : (v.ToString() ?? "")).Trim(); } catch { return ""; }
    }
    static string Num(TypedValue? v)
    {
        if (v == null) return "";
        try { var n = v.TryCast<NumericTypedValue>(); if (n != null) return ((long)n.Value.GetDouble()).ToString(System.Globalization.CultureInfo.InvariantCulture); } catch { }
        return "";
    }
}
