using DateTime = System.DateTime;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using SI.Bindable;
using SI.Bindable.Reference.Core;
using SI.Core;
using SI.Interop;

namespace Archivix;

// Bouton « Observer » relié aux recruteurs du jeu (0.22.0). Le plugin fait ce que fait la loupe du jeu
// (PersonGradeOrScoutCell) : il lit l'action « Superviser joueur » que le jeu propose pour ce joueur
// (ScoutPlayerSpeakTo > Actions > PrimaryNpcWithActions > Actions > AllActions), montre la question du jeu (elle
// peut annoncer un coût pris sur le budget de recherche), et n'envoie la commande du jeu que si le joueur dit oui.
// Rien n'est écrit sans ce oui ; le joueur sauvegarde lui-même. Hors de l'écran Recrutement ou en match, le jeu ne
// propose pas l'action : on le dit, sans rien envoyer.
static class GameScout
{
    internal enum Step { Idle, Reading, Confirm, Sending, Done, Failed }
    const double ScoutClub = 1467054661;      // ActionID.PersonScoutPlayersClub

    internal static volatile int Rev;
    internal static Step State { get; private set; }
    internal static string For { get; private set; } = "";
    internal static string Text { get; private set; } = "";
    internal static string Yes { get; private set; } = "Oui";
    internal static string No { get; private set; } = "Non";
    static TypedValue? _data, _target;
    static uint _event;
    static volatile bool _busy;

    static void Set(Step s, string text) { State = s; Text = text; Rev++; }
    internal static void Clear() { if (_busy) return; State = Step.Idle; For = ""; Text = ""; _data = null; Rev++; }

    /// <summary>Lit l'action d'observation que le jeu propose pour ce joueur (lecture seule).</summary>
    internal static void Ask(string id, RecruitUi ui)
    {
        if (_busy) return;
        var digits = new string(id.Where(char.IsDigit).ToArray());
        _busy = true; For = id; _data = null; Set(Step.Reading, ui.ScoutReading);
        System.Threading.Tasks.Task.Run(() =>
        {
            try { Read(digits, ui); }
            catch (Exception e) { Plugin.Log.LogWarning("Observer : " + e.Message.Split('\n')[0]); Set(Step.Failed, ui.ScoutFailed); }
            finally { _busy = false; }
        });
    }

    static void Read(string uid, RecruitUi ui)
    {
        var root = Main(Root);
        var human = Get(root, "GameCurrentManager");
        var team = Get(root, "GameCurrentManagerClubTeam");
        var search = Get(human, "HumanPersonSearch", ("team", team), ("Type", TypedValue.Create(0)));
        var list = Get(search, "PersonList");
        TypedValue? person = null;
        if (list != null)
            foreach (var it in Main(() => List(list).Select(x => TypedValue.CreateCopyFrom(x)).ToList()))
            {
                var v = Get(it, "UniqueId");
                if (v != null && Main(() => Num(v)) == uid) { person = it; break; }
            }
        if (person == null) { Set(Step.Failed, ui.ScoutNotListed); return; }
        var already = Get(person, "IsBeingScouted", ("human", human));
        if (already != null && Main(() => Str(already)) == "True") { Set(Step.Done, ui.ScoutAlready); return; }
        var speak = Get(person, "ScoutPlayerSpeakTo", ("human", human));
        var acts = Get(speak, "Actions");
        var found = acts == null ? null : Main(() =>
        {
            var npc = Field(acts, "PrimaryNpcWithActions");
            var all = npc == null ? null : Field(npc, "Actions") is { } a ? Field(a, "AllActions") : null;
            if (all == null) return null;
            foreach (var act in List(all))
            {
                if (Field(act, "ActionID") is not { } aid || Dbl(aid) != ScoutClub) continue;
                if (Field(act, "IsDisabled") is { } dis && Str(dis) == "True") continue;
                if (Field(act, "Event") is not { } ev || Field(act, "ActionData") is not { } data) continue;
                var dlg = Field(act, "ConfirmationDialogData");
                string S(string k) => dlg != null && Field(dlg, k) is { } t ? Str(t) : "";
                return new Found(TypedValue.CreateCopyFrom(data), (uint)Dbl(ev), S("Description"), S("PrimaryButtonText"), S("SecondaryButtonText"),
                    Field(act, "ActionTitle") is { } ti ? Str(ti) : "");
            }
            return null;
        });
        if (found == null) { Set(Step.Failed, ui.ScoutUnavailable); return; }
        _data = found.Data; _event = found.Event; _target = speak;
        if (found.Yes.Length > 0) Yes = found.Yes;
        if (found.No.Length > 0) No = found.No;
        var q = found.Question.Length > 0 ? found.Question : found.Title;
        Set(Step.Confirm, string.Join(" ", q.Split('\n').Select(x => x.Trim()).Where(x => x.Length > 0)));
    }

    sealed record Found(TypedValue Data, uint Event, string Question, string Yes, string No, string Title);

    /// <summary>Le joueur a dit oui : la commande du jeu part, comme depuis son propre bouton.</summary>
    internal static void Confirm(RecruitUi ui)
    {
        if (State != Step.Confirm || _data == null || _busy) return;
        var data = _data; var ev = _event; var target = _target; _data = null;
        Set(Step.Sending, ui.ScoutReading);
        MainThread.Enqueue(() =>
        {
            try
            {
                Send(Target(target), ev, data);
                Plugin.Log.LogInfo($"Observer : commande du jeu envoyée (événement {ev}, joueur {For}).");
                Set(Step.Done, ui.ScoutSent);
            }
            catch (Exception e) { Plugin.Log.LogWarning("Observer : envoi impossible (" + (e.InnerException ?? e).Message.Split('\n')[0] + ")."); Set(Step.Failed, ui.ScoutFailed); }
        });
    }

    // Destinataire de l'événement. Par défaut le jeu lui-même (FM.UI.GameReference) ; « observer.cible » dans le dossier
    // de test permet d'en essayer un autre sans recompiler (game, speak).
    static TypedValue Target(TypedValue? speak)
    {
        var mode = "game";
        try
        {
            var f = System.IO.Path.Combine(BepInEx.Paths.ConfigPath, "fmimmersion-ecrans", "observer.cible");
            if (System.IO.File.Exists(f)) mode = System.IO.File.ReadAllText(f).Trim();
        }
        catch { }
        return mode == "speak" && speak != null ? speak : Root()!;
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

    // --- Lecture ---
    static TypedValue? Root() { var r = TypedValue.GetReferenceTypedValue(); r.SetValue(FM.UI.GameReference.GetInstance() ?? new FM.UI.GameReference()); return r; }
    static T Main<T>(Func<T> f) => MainThread.Run(f).GetAwaiter().GetResult();
    static TypedValue? Get(TypedValue? src, string prop, params (string, TypedValue?)[] ctx) =>
        src == null ? null : TrainingPlacer.Ask(() => src, prop, ctx.Select(c => (c.Item1, (Func<TypedValue?>)(() => c.Item2))).ToArray(), 4000);
    static Il2CppSystem.Object? Obj(TypedValue v) => v.IsNull ? null : v.TryCast<ReferenceTypedValue>()?.Value;
    static string Name(uint id) { try { return Probe.PropName(id); } catch { return "#" + id; } }
    static TypedValue? Field(TypedValue v, string name)
    {
        var r = Obj(v)?.TryCast<Record>();
        if (r != null) foreach (var kv in r) if (Name(kv.Key) == name) return kv.Value == null || kv.Value.IsNull ? null : kv.Value;
        return null;
    }
    static List<TypedValue> List(TypedValue v)
    {
        var res = new List<TypedValue>();
        var l = Obj(v)?.TryCast<Il2CppSystem.Collections.Generic.List<TypedValue>>();
        if (l != null) foreach (var x in l) if (x != null) res.Add(x);
        return res;
    }
    static double Dbl(TypedValue v) { try { var n = v.TryCast<NumericTypedValue>(); if (n != null) return n.Value.GetDouble(); } catch { } return double.NaN; }
    static string Num(TypedValue v) { var d = Dbl(v); return double.IsNaN(d) ? Str(v) : ((long)d).ToString(System.Globalization.CultureInfo.InvariantCulture); }
    static string Str(TypedValue v)
    {
        string? s = null;
        try { s = Obj(v) is { } o ? o.ToString() : v.AsString(); } catch { }
        if (s == null) return "";
        int a = s.IndexOf('\u0002');
        if (a >= 0) { int b = s.IndexOf('\u0001', a); s = b > a ? s.Substring(a + 1, b - a - 1) : s[(a + 1)..]; }
        return s;
    }
}
