import {
  POS_LABEL,
  gazetteIssues,
  homeOverview,
  lineupAdvice,
  officialResults,
  opponentReport,
  pendingConference,
  summarize,
  type Decision,
  type FmPlayer,
  type FmSnapshot,
  type GameSlot,
  type PosCode,
  type SquadAt,
  type StarterAdvice,
  buildProject,
  clubFinances,
  clubIdentity,
  storedTargets,
  matchStats,
  effectiveness,
  gameInstructions,
  gamePlayerInstructions,
  instructionBudget,
  instructionLoad,
  matchPlan,
  matchReview,
  oppositionInstructions,
  playerInstructions,
  tactAbility,
  tacticGap,
  tacticTodo,
  teamAdvice,
} from '@fm-immersion/module-fm';
import { useQuery } from '@tanstack/react-query';
import { useEffect, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link } from 'react-router-dom';
import { useCareer, useCareerStore, type BriefLine, type XiLine } from '../lib/career';
import { followUpText, useCoachMemory } from '../lib/coach-memory';
import { getWebhook } from '../lib/discord';
import { getGazetteAuto } from '../lib/gazette-auto';
import { storyText } from '../lib/gazette-text';
import { getPhotoMode } from '../lib/photo-events';
import { usePressHeld } from '../lib/press';
import { readScoped, useFmSaveScope, writeScoped } from '../lib/save-store';
import { readPlaced, useAutoTraining } from '../lib/training-auto';
import { useDecisions, useDecisionVals } from './FmDecisions';
import { checkText, useTacticChoice } from './FmTactic';
import { useTodoDone, useTodoLines } from './FmTacticAdvice';
import { fitPct, PlayerLink, useCoach } from './FmUi';
import { fmData } from '../lib/data';
import { recruitLines, recruitNeeds } from '../lib/recruit-ingame';
import { squadRows } from '../lib/squad-ingame';
import { tacticBoard } from '../lib/tactic-ingame';

/*
 * Feuille du jour (thème « Feuille de match », 12/12/2026) : l'écran d'ouverture répond à « qu'est-ce que je fais
 * maintenant ? » sans un clic. Trois blocs, du plus pressé au plus calme :
 *   1. Avant le prochain match : le onze probable, avec les changements de l'adjoint écrits sur la ligne, que le joueur
 *      tranche sur place (« Je change » / « Je garde ») ; l'adversaire et l'état du groupe à côté.
 *   2. À trancher : au plus quatre décisions, classées par échéance, avec leur bouton sur la ligne.
 *   3. Tourne tout seul : ce que l'appli fait sans lui (entraînement, gazette, Discord, photos, presse), discret quand
 *      tout va bien.
 * Règles : le verdict avant le chiffre, seulement ce qui demande son attention, on décide là où on lit.
 */

const SHOWN = 4;
const NOTED_KEY = 'fmi.sheet.noted.v1';
const KEPT_KEY = 'fmi.sheet.kept.v1';
/** Écran du détail de chaque type de décision. */
const KIND_VIEW: Record<Decision['kind'], string> = { contract: 'contracts', recruit: 'project', departure: 'mercato', tactic: 'tactic' };
/** Ordre de lecture d'un terrain : gardien, défense, milieu, attaque. */
const ROW_ORDER: readonly PosCode[] = ['GB', 'DLG', 'DG', 'DC', 'DD', 'DLD', 'MDF', 'MG', 'MC', 'MD', 'MOG', 'MOC', 'MOD', 'BT'];

type Urgency = 'now' | 'soon' | 'later' | 'match';
const URGENCY_TONE: Record<Urgency, string> = { now: 'text-corail', soon: 'text-orange-fonce', later: 'text-brun', match: 'text-brun' };

/** Urgence d'une échéance : sous trois mois, urgent ; sous huit mois, bientôt. */
export function urgencyOf(deadline: string | null, gameDate: string): Urgency {
  if (!deadline) return 'match';
  const days = (Date.parse(`${deadline.slice(0, 10)}T00:00:00Z`) - Date.parse(`${gameDate.slice(0, 10)}T00:00:00Z`)) / 86_400_000;
  return days <= 92 ? 'now' : days <= 245 ? 'soon' : 'later';
}

const decisionKey = (d: Decision) => `${d.kind}|${d.action}|${d.players.map((p) => p.id).join(',')}|${d.pos ?? ''}`;

/** Une liste de clés gardée par carrière (décisions notées, changements gardés). */
function useScopedKeys(key: string): [string[], (k: string) => void] {
  const scope = useFmSaveScope();
  const [list, setList] = useState<string[]>(() => readScoped<string[]>(key, scope, []));
  const toggle = (k: string) => {
    const next = list.includes(k) ? list.filter((x) => x !== k) : [...list, k].slice(-200);
    setList(next);
    writeScoped(key, scope, next);
  };
  return [list, toggle];
}

export function FmSheet({
  snap,
  players,
  folder,
  history,
  entries,
  go,
  gameFormation = null,
  lineup = null,
  gameTactic = null,
  onTodo,
}: {
  snap: FmSnapshot;
  players: FmPlayer[];
  folder: string;
  history?: SquadAt[];
  entries?: { gameDate: string; data: FmSnapshot }[];
  go: (view: string) => void;
  gameFormation?: string | null;
  lineup?: GameSlot[] | null;
  gameTactic?: string | null;
  onTodo?: (views: string[]) => void;
}) {
  const { t } = useTranslation();
  const { engine, avail, plan, fromGame, built, style } = useTacticChoice(players, folder, gameFormation, lineup, gameTactic);
  const advice = useMemo(() => (plan ? lineupAdvice(engine, plan, avail, built ? 'built' : fromGame ? 'game' : 'suggested') : null), [engine, plan, avail, built, fromGame]);
  const decisionList = useDecisions(snap, players, folder, history);
  const [done, toggleDone] = useTodoDone();
  const [kept, toggleKept] = useScopedKeys(KEPT_KEY);
  const [noted, toggleNoted] = useScopedKeys(NOTED_KEY);

  // Ce qui reste à faire, par écran : une pastille dans le menu du haut.
  const swaps = useMemo(() => advice?.starters ?? [], [advice]);
  const swapWhat = (a: StarterAdvice) => (plan ? t('fm.tac.todo.starter', { pos: POS_LABEL[plan.slots[a.slot]!.pos], better: a.better.name, starter: a.starter.name }) : '');
  const openSwaps = swaps.filter((a) => !done.includes(swapWhat(a)) && !kept.includes(swapWhat(a)));
  const openDecisions = decisionList.filter((d) => !noted.includes(decisionKey(d)));
  const todoSig = `${openSwaps.length}|${openDecisions.map((d) => d.kind).join(',')}`;
  useEffect(() => {
    if (!onTodo) return;
    const views = [...(openSwaps.length ? ['tactic'] : []), ...new Set(openDecisions.map((d) => KIND_VIEW[d.kind]))];
    onTodo(views);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [todoSig]);

  // Ce que l'adjoint a encore à te dire, déjà rédigé : repris en tête des écrans du club et dans FM27 (accueil
  // « Jour de match »). Les changements du onze d'abord, puis les décisions par échéance.
  const scope = useFmSaveScope();
  const vals = useDecisionVals();
  const setBrief = useCareerStore((s) => s.setBrief);
  // La mémoire du « pourquoi » : l'adjoint revient sur tes anciennes décisions (il maintient son avis ou reconnaît son erreur).
  const { i18n: i18nMemory } = useTranslation();
  const memory = useCoachMemory(scope.saveId, players, snap.gameDate);
  const decideSwap = (a: StarterAdvice, choice: 'followed' | 'kept' | null) => {
    const pos = plan?.slots[a.slot]?.pos;
    if (pos) memory.decideStarter(a, pos, choice);
  };
  const TONE: Record<Urgency, BriefLine['tone']> = { now: 'bad', soon: 'warn', match: 'warn', later: 'info' };
  const briefJson = JSON.stringify([
    ...memory.followUps.map((f): BriefLine => ({ key: `memory|${f.key}`, view: 'tactic', tone: f.tone, text: followUpText(t, f, i18nMemory.language), action: t('sheet.see') })),
    ...openSwaps.map((a): BriefLine => ({ key: `swap|${swapWhat(a)}`, view: 'tactic', tone: 'warn', text: swapWhat(a), action: t('sheet.see') })),
    ...openDecisions.map((d): BriefLine => {
      const v = vals(d);
      return {
        key: decisionKey(d),
        view: KIND_VIEW[d.kind],
        tone: TONE[urgencyOf(d.deadline, snap.gameDate)],
        text: `${t(`fm.dec.action.${d.action}`, v)} : ${t(`fm.dec.why.${d.why}`, v)}`,
        action: t('sheet.see'),
      };
    }),
  ]);
  useEffect(() => setBrief({ at: `${scope.saveId}|${snap.gameDate}`, items: JSON.parse(briefJson) }), [briefJson, scope.saveId, snap.gameDate, setBrief]);

  // Le onze et le verdict de l'adjoint sur chaque titulaire, en quelques mots : repris dans l'écran Effectif de FM27.
  const setXi = useCareerStore((s) => s.setXi);
  const { i18n } = useTranslation();
  const xiJson = JSON.stringify(
    (plan?.slots ?? []).flatMap((sl, i): XiLine[] => {
      const p = sl.player;
      if (!p) return [];
      const swap = openSwaps.find((a) => a.slot === i);
      const rating =
        p.avgRating != null
          ? new Intl.NumberFormat(i18n.resolvedLanguage, { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(p.avgRating)
          : null;
      // Le numéro du maillot, lu dans le relevé du jeu (absent : pas de numéro sur la carte).
      const raw = ((Array.isArray(snap.players) ? snap.players : []) as { id?: unknown; squadNumber?: unknown }[]).find((r) => String(r.id) === String(p.id))?.squadNumber;
      const num = typeof raw === 'number' && raw > 0 ? raw : 0;
      const [tone, line]: [XiLine['tone'], string] = p.injury
        ? ['bad', t('ingameToday.squad.injured')]
        : p.suspension
          ? ['bad', t('ingameToday.squad.suspended')]
          : swap
            ? ['warn', t('ingameToday.squad.swap', { better: swap.better.name })]
            : p.condition != null && p.condition < 85
              ? ['warn', t('ingameToday.squad.tired', { n: Math.round(p.condition) })]
              : rating && p.avgRating! >= 7
                ? ['good', t('ingameToday.squad.form', { rating })]
                : rating
                  ? ['info', t('ingameToday.squad.rating', { rating })]
                  : ['info', t('ingameToday.squad.ready')];
      return [{ id: String(p.id), pos: POS_LABEL[sl.pos], name: p.name, line, tone, num }];
    }),
  );
  useEffect(() => setXi({ at: `${scope.saveId}|${snap.gameDate}`, items: JSON.parse(xiJson) }), [xiJson, scope.saveId, snap.gameDate, setXi]);

  // « Rentre-t-il chez nous ? » : les joueurs suivis jugés pour le projet et l'identité du club, repris dans l'écran
  // Recrutement de FM27.
  const setRecruit = useCareerStore((s) => s.setRecruit);
  const [coach] = useCoach();
  const { data: targetRows } = useQuery({ queryKey: ['fm', scope.saveId, 'targets', snap.gameDate], queryFn: () => fmData.targets(scope.saveId!), enabled: !!scope.saveId });
  const recruitJson = useMemo(() => {
    const own = players.filter((p) => !p.injury && Object.keys(p.attributes).length);
    const project = buildProject(engine, own, coach);
    const culture = clubIdentity(snap);
    if (!project || !targetRows) return JSON.stringify({ culture, items: [] });
    const budget = clubFinances(snap, players).transferBudget ?? null;
    const known = ((Array.isArray(snap.players) ? snap.players : []) as { nationality?: unknown }[]).flatMap((r) => (typeof r.nationality === 'string' ? [r.nationality] : []));
    // Stats de match de l'effectif : le relevé le plus récent qui en contient (le dernier peut être vide).
    let squadStats = matchStats(snap);
    if (![...squadStats.values()].some((x) => (x.minutes ?? 0) > 0)) {
      for (const e of [...(entries ?? [])].sort((x, y) => y.gameDate.localeCompare(x.gameDate))) {
        const m = matchStats(e.data);
        if ([...m.values()].some((x) => (x.minutes ?? 0) > 0)) {
          squadStats = m;
          break;
        }
      }
    }
    const input = { engine, project, targets: storedTargets(targetRows, players), squad: players, culture, known, budget, squadStats, lang: i18n.resolvedLanguage };
    return JSON.stringify({ culture, items: recruitLines(t, input), needs: recruitNeeds(t, input) });
  }, [engine, players, coach, snap, targetRows, entries, t, i18n.resolvedLanguage]);
  useEffect(() => setRecruit({ at: `${scope.saveId}|${snap.gameDate}`, ...JSON.parse(recruitJson) }), [recruitJson, scope.saveId, snap.gameDate, setRecruit]);

  // L'effectif en table pour l'écran Effectif de FM27 : stats de match colorées par ligne, note de projet.
  const setSquadTable = useCareerStore((s) => s.setSquadTable);
  const squadJson = useMemo(() => {
    const own = players.filter((p) => !p.injury && Object.keys(p.attributes).length);
    const numbers = new Map(
      ((Array.isArray(snap.players) ? snap.players : []) as { id?: unknown; squadNumber?: unknown }[]).flatMap((r) =>
        typeof r.squadNumber === 'number' && r.squadNumber > 0 ? [[String(r.id), r.squadNumber] as const] : [],
      ),
    );
    const older = [...(entries ?? [])].sort((a, b) => b.gameDate.localeCompare(a.gameDate)).map((e) => e.data);
    const starters = (plan?.slots ?? []).flatMap((sl) => (sl.player ? [String(sl.player.id)] : []));
    return JSON.stringify(squadRows(t, { engine, project: buildProject(engine, own, coach), players, snapshots: [snap, ...older], starters, numbers, lang: i18n.resolvedLanguage }));
  }, [engine, players, coach, snap, entries, plan, t, i18n.resolvedLanguage]);
  useEffect(() => setSquadTable({ at: `${scope.saveId}|${snap.gameDate}`, rows: JSON.parse(squadJson) }), [squadJson, scope.saveId, snap.gameDate, setSquadTable]);

  // La tactique jouée, jugée sur ce qu'elle produit : reprise dans l'écran Tactiques de FM27. Même calcul que
  // l'écran Tactique de l'appli (bilan des matchs, corrections des consignes, liste « À changer dans FM27 »).
  const setTactic = useCareerStore((s) => s.setTactic);
  const tacticTodoItems = useMemo(() => {
    if (!plan || !style || !fromGame) return [];
    const gameTi = gameInstructions(snap);
    const gamePi = gamePlayerInstructions(snap);
    const review = matchReview(entries ?? [], gameTactic);
    const tiBase: 'style' | 'game' = gameTi && Object.keys(gameTi.ti).length > 0 ? 'game' : 'style';
    const tiAdvice = teamAdvice(plan, style, gameTi, tiBase, tiBase === 'game' && review.scoped ? review.findings : []);
    const budget = instructionBudget(style, tactAbility(avail), instructionLoad(snap).understanding);
    const stats = matchStats(snap);
    const list = plan.slots.flatMap((sl) => {
      if (!sl.player) return [];
      const st = stats.get(sl.player.id);
      const supported = playerInstructions(engine, sl, style, plan.slots, 3, st).list;
      return [{ player: sl.player, list: budget < 3 ? playerInstructions(engine, sl, style, plan.slots, budget, st).list : supported, supported, game: gamePi.get(sl.player.id) ?? null }];
    });
    return tacticTodo({ team: tiBase === 'game' ? tiAdvice : null, lineup: advice, players: list, budget });
  }, [engine, plan, style, fromGame, snap, entries, gameTactic, avail, advice]);
  const tacticLines = useTodoLines(tacticTodoItems, plan!, engine);
  const TAG: Record<string, string> = { team: 'team', starter: 'starter', piChange: 'player', piAdd: 'player', piRemove: 'player', role: 'role' };
  const tacticLinesJson = JSON.stringify(tacticLines.map((l) => ({ tag: t(`fm.tac.todo.tag.${TAG[l.it.kind]}`), what: l.what, why: l.why, player: TAG[l.it.kind] === 'player' })));
  const tacticJson = useMemo(() => {
    if (!plan || !style) return 'null';
    const opp = opponentReport(snap);
    const threat = typeof (snap.nextMatch as { threatLevel?: unknown } | null | undefined)?.threatLevel === 'string' ? (snap.nextMatch as { threatLevel: string }).threatLevel : null;
    return JSON.stringify(
      tacticBoard(t, {
        engine,
        plan,
        name: gameTactic ?? plan.form,
        fromGame,
        review: matchReview(entries ?? [], gameTactic),
        todo: JSON.parse(tacticLinesJson),
        gap: tacticGap(engine, plan),
        eff: effectiveness(snap),
        opp,
        adjust: opp ? matchPlan(style, opp, plan, threat) : null,
        orders: opp ? oppositionInstructions(opp, style) : [],
        balance: engine.balance(plan, style).map((c) => ({
          status: c.status,
          title: t(`fm.tac.check.${c.id}.title`),
          text: checkText(t, c, (x) => new Intl.NumberFormat(i18n.resolvedLanguage, { maximumFractionDigits: 1 }).format(x)),
          tip: t(`fm.tac.check.${c.id}.tip`, { defaultValue: '' }),
        })),
        players,
        lang: i18n.resolvedLanguage,
      }),
    );
  }, [engine, plan, style, snap, players, entries, gameTactic, fromGame, tacticLinesJson, t, i18n.resolvedLanguage]);
  useEffect(() => setTactic({ at: `${scope.saveId}|${snap.gameDate}`, board: JSON.parse(tacticJson) }), [tacticJson, scope.saveId, snap.gameDate, setTactic]);

  return (
    <div className="-mx-6 -my-5 flex min-h-[calc(100vh-5.5rem)] flex-col xl:-mx-10">
      <div className="grid flex-1 lg:grid-cols-[minmax(0,1fr)_26rem]">
        <div className="min-w-0 space-y-6 border-canard px-6 py-5 lg:border-r xl:px-8">
          <BeforeMatch snap={snap} players={players} plan={plan} form={plan?.form || gameFormation || ''} swaps={swaps} swapWhat={swapWhat} done={done} toggleDone={toggleDone} kept={kept} toggleKept={toggleKept} onDecide={decideSwap} />
          <LatestNews snap={snap} players={players} entries={entries ?? []} />
        </div>
        <div className="min-w-0 px-6 py-5">
          <ToDecide snap={snap} list={decisionList} noted={noted} toggleNoted={toggleNoted} go={go} />
        </div>
      </div>
      <Automatic snap={snap} entries={entries ?? []} />
    </div>
  );
}

function SectionTitle({ no, children, aside }: { no: string; children: React.ReactNode; aside?: React.ReactNode }) {
  return (
    <h2 className="feuille-sec font-sans">
      <span className="feuille-no">{no}</span>
      {children}
      {aside && <span className="ml-auto text-sm font-medium normal-case tracking-normal text-brun">{aside}</span>}
    </h2>
  );
}

/** Bloc 1 : le prochain match, le onze probable et les changements de l'adjoint, l'adversaire et l'état du groupe. */
function BeforeMatch({
  snap,
  players,
  plan,
  form,
  swaps,
  swapWhat,
  onDecide,
  done,
  toggleDone,
  kept,
  toggleKept,
}: {
  snap: FmSnapshot;
  players: FmPlayer[];
  plan: ReturnType<typeof useTacticChoice>['plan'];
  form: string;
  swaps: StarterAdvice[];
  swapWhat: (a: StarterAdvice) => string;
  onDecide: (a: StarterAdvice, choice: 'followed' | 'kept' | null) => void;
  done: string[];
  toggleDone: (k: string) => void;
  kept: string[];
  toggleKept: (k: string) => void;
}) {
  const { t } = useTranslation();
  const next = useMemo(() => summarize(snap, players).nextMatch, [snap, players]);
  const opp = useMemo(() => opponentReport(snap), [snap]);
  const numbers = useMemo(
    () =>
      new Map(
        ((Array.isArray(snap.players) ? snap.players : []) as { id?: unknown; squadNumber?: unknown }[]).flatMap((r) =>
          typeof r.squadNumber === 'number' && r.squadNumber >= 0 ? [[String(r.id), r.squadNumber] as const] : [],
        ),
      ),
    [snap.players],
  );
  const bySlot = new Map(swaps.map((a) => [a.slot, a]));
  const rows = plan
    ? plan.slots
        .map((_, i) => i)
        .sort((a, b) => ROW_ORDER.indexOf(plan.slots[a]!.pos) - ROW_ORDER.indexOf(plan.slots[b]!.pos) || plan.slots[a]!.x - plan.slots[b]!.x)
    : [];
  const starters = new Set(plan?.slots.flatMap((s) => (s.player ? [s.player.id] : [])) ?? []);
  const bench = (plan?.subs ?? []).flatMap((l) => l.slice(0, 1)).filter((p, i, all) => !starters.has(p.id) && all.findIndex((x) => x.id === p.id) === i).slice(0, 7);
  const out = players.filter((p) => p.injury && (p.injuryDays ?? 0) > (next?.inDays ?? 0));
  const xi = plan?.slots.flatMap((s) => (s.player ? [s.player] : [])) ?? [];
  const avg = (f: (p: FmPlayer) => number | null) => {
    const v = xi.map(f).filter((x): x is number => x != null);
    return v.length ? Math.round(v.reduce((a, b) => a + b, 0) / v.length) : null;
  };
  const condition = avg((p) => p.condition);
  const sharpness = avg((p) => p.sharpness);
  const back = players.filter((p) => p.injury && (p.injuryDays ?? 0) <= (next?.inDays ?? 0)).map((p) => p.name.split(' ').at(-1));
  const pending = swaps.filter((a) => !done.includes(swapWhat(a)) && !kept.includes(swapWhat(a))).length;
  const pct = (v: number | null) => (v == null ? '–' : `${v} %`);

  return (
    <section aria-labelledby="sheet-before">
      <SectionTitle
        no="1"
        aside={next ? [t(next.home === false ? 'sheet.away' : next.home ? 'sheet.home' : 'sheet.neutral'), next.competition, pending ? t('sheet.changes', { count: pending }) : t('sheet.noChange')].filter(Boolean).join(' · ') : undefined}
      >
        <span id="sheet-before">{next ? t('sheet.before', { opponent: next.opponent }) : t('sheet.noMatch')}</span>
      </SectionTitle>
      {plan ? (
        <div className="grid gap-6 xl:grid-cols-[minmax(0,1fr)_15.5rem]">
          <div className="min-w-0">
            <table className="w-full text-[0.95rem]">
              <thead>
                <tr className="text-left">
                  <th className="feuille-label w-10 pb-1.5 font-normal">{t('sheet.col.no')}</th>
                  <th className="feuille-label w-16 pb-1.5 font-normal">{t('sheet.col.pos')}</th>
                  <th className="feuille-label pb-1.5 font-normal">{t('sheet.col.xi')}</th>
                  <th className="feuille-label w-14 pb-1.5 font-normal">{t('sheet.col.cond')}</th>
                  <th className="w-px" />
                </tr>
              </thead>
              <tbody>
                {rows.map((i) => {
                  const sl = plan.slots[i]!;
                  const p = sl.player;
                  const a = bySlot.get(i);
                  const what = a ? swapWhat(a) : '';
                  const isDone = !!a && done.includes(what);
                  const isKept = !!a && kept.includes(what);
                  const open = !!a && !isDone && !isKept;
                  const cond = p?.condition == null ? null : Math.round(p.condition);
                  return (
                    <tr key={i} className={`border-b border-canard/15 ${open ? 'bg-orange/25' : ''}`}>
                      <td className="py-1.5 font-mono font-semibold">{p ? (numbers.get(p.id) ?? '') : ''}</td>
                      <td className="py-1.5 font-mono text-sm">{POS_LABEL[sl.pos]}</td>
                      <td className="py-1.5">
                        {a && !isKept ? (
                          <>
                            <span className="text-brun line-through decoration-[1.5px]">{a.starter.name}</span> <b>→ <PlayerLink player={a.better} face={false} /></b>{' '}
                            <span className="whitespace-nowrap text-sm text-brun">{t('sheet.swapWhy', { better: fitPct(a.betterFit), starter: fitPct(a.starterFit) })}</span>
                          </>
                        ) : p ? (
                          <PlayerLink player={p} face={false} />
                        ) : (
                          <span className="text-brun">–</span>
                        )}
                      </td>
                      <td className={`py-1.5 tabular-nums ${cond != null && cond < 81 ? 'text-corail' : ''}`}>{cond ?? '–'}</td>
                      <td className="whitespace-nowrap py-1.5 pl-2 text-right">
                        {open && (
                          <span className="inline-flex gap-1.5">
                            <button type="button" className="feuille-btn plein" onClick={() => { toggleDone(what); if (a) onDecide(a, 'followed'); }}>
                              {t('sheet.change')}
                            </button>
                            <button type="button" className="feuille-btn discret" onClick={() => { toggleKept(what); if (a) onDecide(a, 'kept'); }}>
                              {t('sheet.keep')}
                            </button>
                          </span>
                        )}
                        {(isDone || isKept) && (
                          <button type="button" className="text-xs text-brun hover:text-canard hover:underline" onClick={() => { if (isDone) toggleDone(what); else toggleKept(what); if (a) onDecide(a, null); }} title={t('sheet.undo')}>
                            {t(isDone ? 'sheet.changed' : 'sheet.kept')} ↺
                          </button>
                        )}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
            {(bench.length > 0 || out.length > 0) && (
              <p className="mt-2 text-sm text-brun">
                {bench.length > 0 && t('sheet.bench', { list: bench.map((p) => p.name.split(' ').at(-1)).join(', ') })}
                {bench.length > 0 && out.length > 0 && ' · '}
                {out.length > 0 && t('sheet.out', { list: out.map((p) => `${p.name.split(' ').at(-1)} (${p.injuryDays ?? '?'} j)`).join(', ') })}
              </p>
            )}
          </div>
          <div>
            {(opp || next) && (
              <>
                <p className="feuille-label mb-1">{t('sheet.opponent')}</p>
                <p className="text-2xl font-bold leading-none">
                  {opp?.name ?? next?.opponent}
                  {opp?.position && <span className="text-lg">, {opp.position}</span>}
                </p>
                {opp?.manager.name && <p className="mt-1 text-brun">{[opp.manager.name, opp.manager.formation].filter(Boolean).join(' · ')}</p>}
                {opp?.scorer && (
                  <div className="mt-3 border-[1.5px] border-canard px-2.5 py-2">
                    <p className="feuille-label">{t('sheet.danger')}</p>
                    <p className="font-bold">{opp.scorer.name}</p>
                    {opp.scorer.value != null && <p className="text-sm">{t('sheet.goals', { count: opp.scorer.value })}</p>}
                  </div>
                )}
              </>
            )}
            <p className="feuille-label mb-1 mt-4">{t('sheet.us')}</p>
            <dl className="text-[0.95rem]">
              <div className="flex justify-between border-b border-canard/15 py-1">
                <dt>{t('sheet.condition')}</dt>
                <dd className={`font-semibold tabular-nums ${condition != null && condition < 85 ? 'text-corail' : ''}`}>{pct(condition)}</dd>
              </div>
              <div className="flex justify-between border-b border-canard/15 py-1">
                <dt>{t('sheet.sharpness')}</dt>
                <dd className={`font-semibold tabular-nums ${sharpness != null && sharpness < 75 ? 'text-corail' : ''}`}>{pct(sharpness)}</dd>
              </div>
              {back.length > 0 && (
                <div className="flex justify-between gap-3 border-b border-canard/15 py-1">
                  <dt>{t('sheet.back')}</dt>
                  <dd className="text-right font-semibold">{back.join(', ')}</dd>
                </div>
              )}
            </dl>
          </div>
        </div>
      ) : (
        <p className="text-brun">{t('fm.tac.noAttributes')}</p>
      )}
    </section>
  );
}

/** Bloc 2 : les décisions à prendre, les plus pressées d'abord, tranchées sur la ligne. */
function ToDecide({ snap, list, noted, toggleNoted, go }: { snap: FmSnapshot; list: Decision[]; noted: string[]; toggleNoted: (k: string) => void; go: (view: string) => void }) {
  const { t, i18n } = useTranslation();
  const vals = useDecisionVals();
  const [showNoted, setShowNoted] = useState(false);
  const date = new Intl.DateTimeFormat(i18n.resolvedLanguage, { day: 'numeric', month: 'long', year: 'numeric' });
  const RANK: Record<Urgency, number> = { now: 0, soon: 1, match: 2, later: 3 };
  const open = list
    .filter((d) => !noted.includes(decisionKey(d)))
    .map((d, i) => ({ d, i, u: urgencyOf(d.deadline, snap.gameDate) }))
    .sort((a, b) => RANK[a.u] - RANK[b.u] || (a.d.deadline ?? '9').localeCompare(b.d.deadline ?? '9') || a.i - b.i);
  const shown = open.slice(0, SHOWN);
  const done = list.filter((d) => noted.includes(decisionKey(d)));
  return (
    <section aria-labelledby="sheet-decide">
      <SectionTitle no="2" aside={open.length ? t('sheet.decideCount', { shown: shown.length, total: open.length }) : undefined}>
        <span id="sheet-decide">{t('sheet.decide')}</span>
      </SectionTitle>
      {shown.length ? (
        <ol>
          {shown.map(({ d, u }, n) => {
            const v = vals(d);
            return (
              <li key={decisionKey(d)} className="grid grid-cols-[1.5rem_minmax(0,1fr)] gap-2.5 border-b border-canard/15 py-2.5">
                <span className="font-mono text-xl font-semibold leading-none">{n + 1}</span>
                <div>
                  <div className="flex items-start gap-2">
                    <b className="text-base leading-snug">{t(`fm.dec.action.${d.action}`, v)}</b>
                    <span className={`feuille-stamp ml-auto mt-0.5 ${URGENCY_TONE[u]}`}>{t(`sheet.urgency.${u}`)}</span>
                  </div>
                  <p className="mt-0.5 leading-snug">{t(`fm.dec.why.${d.why}`, v)}</p>
                  {d.deadline && <p className="text-sm text-brun">{t('fm.dec.before', { date: date.format(new Date(`${d.deadline}T00:00:00Z`)) })}</p>}
                  <div className="mt-1.5 flex gap-1.5">
                    <button type="button" className="feuille-btn plein" onClick={() => toggleNoted(decisionKey(d))}>
                      {t('sheet.noted')}
                    </button>
                    <button type="button" className="feuille-btn discret" onClick={() => go(KIND_VIEW[d.kind])}>
                      {t('sheet.see')}
                    </button>
                  </div>
                </div>
              </li>
            );
          })}
        </ol>
      ) : (
        <p className="py-2 text-brun">{t('sheet.nothing')}</p>
      )}
      {open.length > shown.length && (
        <p className="mt-2 text-sm text-brun">
          {t('sheet.moreDecisions', { count: open.length - shown.length })}{' '}
          <button type="button" className="font-semibold text-orange-fonce underline" onClick={() => go('mercato')}>
            {t('layout.navShort.mercato')}
          </button>
        </p>
      )}
      {done.length > 0 && (
        <div className="mt-3 text-sm">
          <button type="button" className="text-brun hover:text-canard hover:underline" onClick={() => setShowNoted(!showNoted)} aria-expanded={showNoted}>
            {t('sheet.notedCount', { count: done.length })} {showNoted ? '▴' : '▾'}
          </button>
          {showNoted && (
            <ul className="mt-1">
              {done.map((d) => (
                <li key={decisionKey(d)} className="flex items-baseline justify-between gap-2 border-b border-canard/10 py-1 text-brun">
                  <span className="line-through">{t(`fm.dec.action.${d.action}`, vals(d))}</span>
                  <button type="button" className="shrink-0 text-xs hover:text-canard hover:underline" onClick={() => toggleNoted(decisionKey(d))}>
                    {t('sheet.undo')}
                  </button>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </section>
  );
}

/** Les dernières nouvelles : le dernier résultat, l'infirmerie, la une de la gazette. */
function LatestNews({ snap, players, entries }: { snap: FmSnapshot; players: FmPlayer[]; entries: { gameDate: string; data: FmSnapshot }[] }) {
  const { t } = useTranslation();
  const last = useMemo(() => officialResults(entries).filter((r) => r.matches === 1).at(-1) ?? null, [entries]);
  const injured = useMemo(() => homeOverview(players, snap.gameDate).alerts.filter((a) => a.kind === 'injured').map((a) => a.player), [players, snap.gameDate]);
  const issue = useMemo(() => gazetteIssues(entries)[0] ?? null, [entries]);
  const une = issue ? (issue.written?.title || storyText(t, issue.club, issue.headline).title) : null;
  if (!last && !issue && !injured.length) return null;
  return (
    <section aria-labelledby="sheet-news">
      <SectionTitle no="+">
        <span id="sheet-news">{t('sheet.news')}</span>
      </SectionTitle>
      <div className="grid border border-canard sm:grid-cols-3">
        <div className="border-b border-canard/15 px-3 py-2 sm:border-b-0 sm:border-r">
          <p className="feuille-label">{t('sheet.newsResult')}</p>
          {last ? (
            <p>
              <b>
                {last.outcome ? t(`sheet.outcome.${last.outcome}`) : ''} {last.goalsFor != null && last.goalsAgainst != null ? `${last.goalsFor}-${last.goalsAgainst}` : ''}
              </b>{' '}
              {t(last.home === false ? 'sheet.atOpponent' : 'sheet.vsOpponent', { opponent: last.opponent ?? '–' })}
            </p>
          ) : (
            <p className="text-brun">–</p>
          )}
        </div>
        <div className="border-b border-canard/15 px-3 py-2 sm:border-b-0 sm:border-r">
          <p className="feuille-label">{t('sheet.newsInjuries')}</p>
          {injured.length ? (
            <p>
              {injured.slice(0, 3).map((p, i) => (
                <span key={p.id}>
                  {i > 0 && ', '}
                  <PlayerLink player={p} face={false} />{' '}
                  <span className="text-sm text-corail">{p.injuryDays != null ? `${p.injuryDays} j` : ''}</span>
                </span>
              ))}
              {injured.length > 3 && <span className="text-brun"> +{injured.length - 3}</span>}
            </p>
          ) : (
            <p>{t('sheet.noInjury')}</p>
          )}
        </div>
        <div className="px-3 py-2">
          <p className="feuille-label">{issue ? t('sheet.newsGazette', { number: issue.number }) : t('layout.navShort.gazette')}</p>
          {une ? (
            <Link to="/gazette" className="font-serif italic hover:underline">
              « {une} »
            </Link>
          ) : (
            <p className="text-brun">–</p>
          )}
        </div>
      </div>
    </section>
  );
}

/** Bloc 3 : ce qui tourne sans le joueur. Une case par relais, rouge seulement si quelque chose coince. */
function Automatic({ snap, entries }: { snap: FmSnapshot; entries: { gameDate: string; data: FmSnapshot }[] }) {
  const { t } = useTranslation();
  const { saveId } = useCareer();
  const [trainingAuto] = useAutoTraining(saveId ?? '');
  const placed = saveId ? Object.keys(readPlaced(saveId)).sort().at(-1) : undefined;
  const webhook = !!getWebhook();
  const gazetteAuto = getGazetteAuto();
  const photos = getPhotoMode();
  const { data: held } = usePressHeld(saveId ?? '');
  const press = useMemo(() => (held ? pendingConference(entries, new Set(held.map((h) => h.key)), held) : null), [entries, held]);
  const dayFmt = new Intl.DateTimeFormat(undefined, { day: '2-digit', month: '2-digit' });
  type Cell = { label: string; state: 'ok' | 'warn' | 'off'; text: string; to: string; action?: string };
  const cells: Cell[] = [
    {
      label: t('sheet.auto.training'),
      state: trainingAuto ? 'ok' : 'off',
      text: trainingAuto ? (placed ? t('sheet.auto.trainingPlaced', { date: dayFmt.format(new Date(`${placed}T12:00:00`)) }) : t('sheet.auto.trainingOn')) : t('sheet.auto.trainingOff'),
      to: '/club/training',
    },
    {
      label: t('sheet.auto.gazette'),
      state: gazetteAuto && webhook ? 'ok' : 'off',
      text: t(gazetteAuto && webhook ? 'sheet.auto.gazetteAuto' : 'sheet.auto.gazetteManual'),
      to: '/gazette',
    },
    { label: t('sheet.auto.discord'), state: webhook ? 'ok' : 'warn', text: t(webhook ? 'sheet.auto.discordOk' : 'sheet.auto.discordOff'), to: '/discord', action: webhook ? undefined : t('sheet.auto.discordLink') },
    { label: t('sheet.auto.photos'), state: photos === 'off' ? 'off' : 'ok', text: t(`sheet.auto.photos_${photos}`), to: '/photos' },
    {
      label: t('sheet.auto.press'),
      state: press ? 'warn' : 'ok',
      text: press ? t('sheet.auto.pressPending', { opponent: press.opponent }) : t('sheet.auto.pressNone'),
      to: '/presse',
      action: press ? t('sheet.auto.pressGo') : undefined,
    },
  ];
  const MARK = { ok: '✓', warn: '!', off: '–' } as const;
  const TONE = { ok: 'text-eau-fonce', warn: 'text-corail', off: 'text-brun' } as const;
  void snap;
  return (
    <section aria-labelledby="sheet-auto" className="sticky bottom-0 z-10 grid border-t-2 border-canard bg-[#EFEBE1] sm:grid-cols-3 lg:grid-cols-[9rem_repeat(5,minmax(0,1fr))]">
      <div className="hidden border-r border-canard px-6 py-3 lg:block xl:pl-8">
        <span className="feuille-no">3</span>
        <h2 id="sheet-auto" className="mt-1 font-sans text-[0.8rem] font-bold uppercase leading-tight tracking-[0.1em]">
          {t('sheet.auto.title')}
        </h2>
      </div>
      {cells.map((c) => (
        <Link key={c.label} to={c.to} className="border-b border-r border-canard/15 px-3.5 py-2.5 hover:bg-canard/[0.04] lg:border-b-0">
          <p className="feuille-label">{c.label}</p>
          <p className="mt-0.5 leading-snug">
            <b className={`font-mono ${TONE[c.state]}`}>{MARK[c.state]}</b> {c.text}
          </p>
          {c.action && <p className="text-sm font-semibold text-orange-fonce underline">{c.action}</p>}
        </Link>
      ))}
    </section>
  );
}
