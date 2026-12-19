import { EFF_COMPONENTS, POS_LABEL, type Effectiveness, type FormationPlan, type MatchPlan, type MatchReview, type OpponentReport, type OppositionInstruction, type TacticEngine, type TacticGap } from '@fm-immersion/module-fm';
import type { TFunction } from 'i18next';

/**
 * « Ta tactique, jugée sur ce qu'elle produit » : l'écran Tactiques de FM27 (plugin 0.22.0). On part de la tactique
 * réellement jouée dans le jeu (son nom, son onze, ses consignes) et de ses matchs : l'adjoint conclut d'abord (la
 * garder, la corriger, la remettre en cause), puis la liste de ce qu'il faut changer dans FM27, les preuves chiffrées
 * (bilan, xG, constats, jauges du jeu), le onze poste par poste et les réglages contre le prochain adversaire.
 * Tout est rédigé ici : le plugin n'affiche que du texte et des tons.
 */

export type Tone = 'good' | 'warn' | 'bad' | 'info';

export interface TacticLine {
  tag: string;
  what: string;
  why: string;
  tone: Tone;
}

export interface TacticSlotView {
  /** Position sur le terrain, en % (x de gauche à droite, y du but adverse vers le nôtre). */
  x: number;
  y: number;
  id: string;
  name: string;
  pos: string;
  role: string;
  /** Note dans ses deux rôles, sur 100 ; vide si personne. */
  fit: string;
  tone: Tone;
  /** Ce que l'adjoint en dit en trois mots (« Poste fragile », « Doublure trop juste »), vide quand le poste est tenu. */
  note: string;
}

export interface TacticBoard {
  name: string;
  form: string;
  verdict: { tone: Tone; head: string; text: string };
  kpis: { label: string; value: string; tone: Tone }[];
  todo: TacticLine[];
  /** Lignes en plus, non montrées (« et 4 autres dans FM Immersion »). */
  todoMore: number;
  findings: { tone: Tone; text: string }[];
  gauges: { label: string; value: number; text: string }[];
  slots: TacticSlotView[];
  gaps: { pos: string; text: string; tone: Tone }[];
  opp: { name: string; sub: string; lines: TacticLine[]; orders: { name: string; pos: string; text: string }[] } | null;
}

const MAX_TODO = 6;
const MAX_FINDINGS = 4;
const MAX_OPP_LINES = 5;
const MAX_ORDERS = 5;
const MAX_GAPS = 4;

const pct = (fit: number | null | undefined) => (fit == null ? '' : String(Math.round(fit * 5)));

export function tacticBoard(
  t: TFunction,
  input: {
    engine: TacticEngine;
    plan: FormationPlan;
    /** Nom de la tactique dans le jeu, sinon celui du style. */
    name: string;
    fromGame: boolean;
    review: MatchReview;
    /** Lignes de « À changer dans FM27 » ; `player` vrai pour une consigne individuelle (« Nom : quoi »). */
    todo: { tag: string; what: string; why: string; player?: boolean }[];
    gap: TacticGap;
    eff: Effectiveness | null;
    opp: OpponentReport | null;
    adjust: MatchPlan | null;
    orders: OppositionInstruction[];
    lang?: string;
  },
): TacticBoard {
  const { plan, review, gap, eff, opp, adjust } = input;
  const en = input.lang === 'en';
  const nf1 = new Intl.NumberFormat(input.lang, { maximumFractionDigits: 1 });
  const nf2 = new Intl.NumberFormat(input.lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  const fmt = (vals: Record<string, number>) => Object.fromEntries(Object.entries(vals).map(([k, v]) => [k, Number.isInteger(v) ? v : k === 'shots' ? nf1.format(v) : nf2.format(v)]));
  const role = (code: string) => {
    const r = input.engine.roles.get(code);
    return (en ? r?.en : r?.fr) ?? r?.fr ?? code;
  };
  const tr = review.trend;
  // Une même consigne individuelle à changer chez plusieurs joueurs : une seule ligne, les noms en tête.
  const grouped: { tag: string; what: string; why: string; names: string[] }[] = [];
  for (const l of input.todo) {
    const cut = l.player ? l.what.indexOf(':') : -1;
    const name = cut > 0 ? l.what.slice(0, cut).trim() : '';
    const rest = cut > 0 ? l.what.slice(cut + 1).trim() : l.what;
    const hit = name ? grouped.find((g) => g.names.length && g.what === rest) : undefined;
    if (hit) hit.names.push(name);
    else grouped.push({ tag: l.tag, what: rest, why: l.why, names: name ? [name] : [] });
  }
  const short = (name: string) => name.split(' ').at(-1) ?? name;
  const todo = grouped.map((g) => ({
    tag: g.tag,
    what: g.names.length > 1 ? `${g.names.map(short).join(', ')} : ${g.what}` : g.names.length ? `${g.names[0]} : ${g.what}` : g.what,
    why: g.names.length > 1 ? `${short(g.names[0]!)} : ${g.why}` : g.why,
  }));
  const n = todo.length;

  // L'adjoint conclut : d'après les matchs de cette tactique quand ils suffisent, sinon d'après ce qu'il reste à régler.
  const judged = review.scoped && !!tr;
  const v = judged ? review.verdict : 'early';
  const [tone, head]: [Tone, string] =
    v === 'doubt'
      ? ['bad', t('ingameToday.tactic.verdict.doubt')]
      : v === 'keep'
        ? n
          ? ['good', t('ingameToday.tactic.verdict.keepFix', { count: n })]
          : ['good', t('ingameToday.tactic.verdict.keep')]
        : n
          ? ['warn', t('ingameToday.tactic.verdict.fix', { count: n })]
          : v === 'open'
            ? ['info', t('ingameToday.tactic.verdict.open')]
            : ['info', t('ingameToday.tactic.verdict.early')];
  const text = !tr
    ? t('fm.tac.review.tooFew', { count: review.recent.length })
    : [
        review.scoped ? t('fm.tac.review.scopeTactic', { count: tr.matches, tactic: input.name }) : t('fm.tac.review.scopeAll', { count: tr.matches }),
        t('fm.tac.review.record', { wins: tr.wins, draws: tr.draws, losses: tr.losses, gf: nf1.format(tr.goalsFor), ga: nf1.format(tr.goalsAgainst) }),
      ].join(' ');

  const kpis: TacticBoard['kpis'] = [];
  if (tr) {
    const ppm = (tr.wins * 3 + tr.draws) / Math.max(1, tr.matches);
    kpis.push({ label: t('ingameToday.tactic.kpi.record', { count: tr.matches }), value: t('fm.tac.review.wdl', { wins: tr.wins, draws: tr.draws, losses: tr.losses }), tone: ppm >= 1.8 ? 'good' : ppm < 1.2 ? 'bad' : 'info' });
    kpis.push({ label: t('ingameToday.tactic.kpi.points'), value: nf2.format(ppm), tone: ppm >= 1.8 ? 'good' : ppm < 1.2 ? 'bad' : 'info' });
    kpis.push({ label: t('ingameToday.tactic.kpi.goals'), value: `${nf1.format(tr.goalsFor)} – ${nf1.format(tr.goalsAgainst)}`, tone: tr.goalsFor > tr.goalsAgainst ? 'good' : tr.goalsFor < tr.goalsAgainst ? 'bad' : 'info' });
    if (tr.xgFor != null && tr.xgAgainst != null)
      kpis.push({ label: t('ingameToday.tactic.kpi.xg'), value: `${nf2.format(tr.xgFor)} – ${nf2.format(tr.xgAgainst)}`, tone: tr.xgFor - tr.xgAgainst >= 0.1 ? 'good' : tr.xgFor < tr.xgAgainst ? 'bad' : 'info' });
    if (tr.possession != null) kpis.push({ label: t('ingameToday.tactic.kpi.possession'), value: `${Math.round(tr.possession)} %`, tone: 'info' });
  }
  if (eff?.overall?.mid != null) kpis.push({ label: t('fm.eff.overall'), value: String(Math.round(eff.overall.mid)), tone: eff.overall.mid >= 70 ? 'good' : eff.overall.mid < 50 ? 'bad' : 'warn' });

  const gauges = eff
    ? EFF_COMPONENTS.flatMap((k) => {
        const r = eff.components[k];
        return r?.mid != null ? [{ label: t(`fm.eff.comp.${k}`), value: Math.round(r.mid), text: String(Math.round(r.mid)) }] : [];
      })
    : [];

  const GAP_TONE: Record<string, Tone> = { hole: 'bad', weak: 'bad', thin: 'warn', ok: 'good' };
  const slots = plan.slots.map((sl, i): TacticSlotView => {
    const g = gap.slots.find((x) => x.slot === i);
    const verdict = g?.verdict ?? 'ok';
    return {
      x: Math.round(sl.x),
      y: Math.round(sl.y),
      id: sl.player ? String(sl.player.id) : '',
      name: sl.player?.name ?? t('fm.gap.verdict.hole'),
      pos: POS_LABEL[sl.pos],
      role: sl.ip === sl.oop ? role(sl.ip) : `${role(sl.ip)} / ${role(sl.oop)}`,
      fit: pct(sl.fit),
      tone: GAP_TONE[verdict] ?? 'info',
      note: verdict === 'ok' ? (g?.subAhead ? t('fm.gap.subAhead') : '') : t(`fm.gap.verdict.${verdict}`),
    };
  });

  const rank: Record<string, number> = { hole: 0, weak: 1, thin: 2, ok: 3 };
  const gaps = gap.slots
    .filter((g) => g.verdict !== 'ok' || g.subAhead)
    .sort((a, b) => rank[a.verdict]! - rank[b.verdict]!)
    .slice(0, MAX_GAPS)
    .map((g) => ({
      pos: POS_LABEL[g.pos],
      tone: GAP_TONE[g.verdict] ?? 'info',
      text:
        g.verdict === 'hole'
          ? t('ingameToday.tactic.gap.hole')
          : g.verdict === 'weak'
            ? t('ingameToday.tactic.gap.weak', { name: g.starter?.name ?? '', fit: pct(g.starterFit), sub: g.sub?.name ?? '–' })
            : g.verdict === 'thin'
              ? g.sub
                ? t('ingameToday.tactic.gap.thin', { name: g.starter?.name ?? '', sub: g.sub.name, fit: pct(g.subFit) })
                : t('ingameToday.tactic.gap.noSub', { name: g.starter?.name ?? '' })
              : t('ingameToday.tactic.gap.subAhead', { name: g.starter?.name ?? '', sub: g.sub?.name ?? '', fit: pct(g.subFit), starterFit: pct(g.starterFit) }),
    }));

  let oppBlock: TacticBoard['opp'] = null;
  if (opp) {
    const lines: TacticLine[] = [];
    if (adjust?.mentality) lines.push({ tag: t('ingameToday.tactic.opp.mentality'), what: t('fm.tac.adjust.mentality', { to: adjust.mentality.to, from: adjust.mentality.from }), why: t(`fm.tac.adjust.reason.${adjust.mentality.reason}`), tone: 'warn' });
    for (const a of adjust?.team ?? [])
      lines.push({ tag: t(`fm.style.${a.phase}`), what: `${a.title} : ${a.label}`, why: t(`fm.tac.adjust.reason.${a.reason}`), tone: 'warn' });
    for (const mk of adjust?.marking ?? [])
      lines.push({ tag: t('fm.tac.adjust.markingTitle'), what: t(`fm.tac.adjust.marking.${mk.reason}${mk.player ? '' : 'NoSlot'}`, { target: mk.target, positions: mk.positions ?? '', player: mk.player ?? '' }), why: '', tone: 'info' });
    const orders = input.orders.slice(0, MAX_ORDERS).map((r) => ({
      name: r.name,
      pos: r.positions ?? '',
      text: [
        r.marking ? `${t('fm.tac.oppScreen.marking')} : ${t('fm.tac.oppScreen.always')}` : '',
        r.pressing ? `${t('fm.tac.oppScreen.pressing')} : ${t(`fm.tac.oppScreen.${r.pressing}`)}` : '',
        r.tackling ? `${t('fm.tac.oppScreen.tackling')} : ${t(`fm.tac.oppScreen.${r.tackling}`)}` : '',
        r.weakFoot ? `${t('fm.tac.oppScreen.foot')} : ${t(`fm.tac.oppScreen.${r.weakFoot}`)}` : '',
      ]
        .filter(Boolean)
        .join('  ·  '),
    }));
    const m = opp.manager;
    oppBlock = {
      name: opp.name ?? t('fm.opp.club'),
      sub: [m.formation, m.mentality, m.pressing, m.marking].filter(Boolean).join('  ·  '),
      lines: lines.slice(0, MAX_OPP_LINES),
      orders,
    };
  }

  return {
    name: input.name,
    form: plan.form,
    verdict: { tone, head, text },
    kpis,
    todo: todo.slice(0, MAX_TODO).map((l) => ({ ...l, tone: 'warn' as Tone })),
    todoMore: Math.max(0, n - MAX_TODO),
    findings: review.findings.slice(0, MAX_FINDINGS).map((f) => ({ tone: f.tone === 'good' ? 'good' : f.tone === 'warn' ? 'bad' : 'info', text: t(`fm.tac.review.finding.${f.id}`, fmt(f.vals)) })),
    gauges,
    slots,
    gaps,
    opp: oppBlock,
  };
}
