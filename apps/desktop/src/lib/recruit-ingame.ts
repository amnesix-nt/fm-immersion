import {
  POS_LABEL,
  attrKey,
  attrOf,
  identityCheck,
  ATTR_GROUPS,
  MIN_STAT_MINUTES,
  STAT_METRICS,
  personalityTone,
  projectCompat,
  valueModel,
  type FmPlayer,
  type IdentityRule,
  type PlayerStats,
  type Project,
  type StoredTarget,
  type TacticEngine,
} from '@fm-immersion/module-fm';
import type { TFunction } from 'i18next';

/**
 * « Rentre-t-il chez nous ? » pour l'écran Recrutement de FM27 (plugin 0.14.0) : chaque joueur suivi, jugé comme dans
 * Mercato › Cibles : ce qu'il apporte au onze du projet (titulaire, doublure, rien), sa note de projet (fait pour notre
 * jeu ?), ce qu'il respecte de l'identité du club voulue par la direction, et son prix face au budget.
 * Tout est rédigé ici ; le plugin affiche.
 */
export interface RecruitLine {
  id: string;
  name: string;
  /** Âge et club. */
  sub: string;
  pos: string;
  tone: 'good' | 'info' | 'warn' | 'bad';
  /** « Titulaire », « Doublure », « N'apporte rien », « À juger ». */
  verdict: string;
  /** La phrase de l'adjoint. */
  line: string;
  /** Lettre de la note de projet (A à E), vide si on ne sait pas. */
  grade: string;
  /** Détail de la note, en une ligne. */
  parts: string;
  identity: (IdentityRule & { note: string })[];
  price: string;
  priceTone: 'info' | 'bad';
  /** Écran « scène » (plugin 0.14.0) : étiquettes sous le nom (âge, postes, club, nationalité, contrat, connaissance). */
  chips: string[];
  /** Le duel au poste : la cible contre le joueur qui tient le poste, sur les qualités du rôle du projet. */
  duel: { over: string; overId: string; overSub: string; rows: { label: string; a: number; b: number }[]; won: number; lost: number; summary: string } | null;
  /** Sa place dans le onze du projet : les onze postes (en %, x de gauche à droite, y du but adverse au sien) et le sien. */
  pitch: { slots: { x: number; y: number }[]; at: number; label: string } | null;
  /** L'argent : part du budget de transfert (0 à 1, null si inconnue), budget et salaire en clair. */
  money: { share: number | null; budget: string; wage: string };
  /** La conclusion de l'adjoint : quoi faire de ce joueur (« Fonce », « Négocie », « Passe ton tour »…) et pourquoi, en une phrase. */
  call: { label: string; tone: 'good' | 'warn' | 'bad' | 'info'; why: string };
  /** Tous ses attributs par famille, face au joueur du duel (`b` null sans rival) ; `key` : l'attribut pèse dans le rôle du projet. */
  /** « Peut-on compter sur lui ? » : ce qu'on sait de sa fiabilité, ligne par ligne, et le verdict d'ensemble. */
  trust: { verdict: string; tone: 'good' | 'warn' | 'bad' | 'info'; rows: { label: string; value: string; tone: 'good' | 'warn' | 'bad' | 'info' }[] };
  /** « Est-ce un bon coup ? » : son niveau dans le rôle face à ton groupe, son prix face à ce niveau, son âge ; et le verdict. */
  worth: { verdict: string; tone: 'good' | 'warn' | 'bad' | 'info'; /** Note du rôle sur 20, en clair (« 11,4 »). */ fit: string; rows: { label: string; value: string; tone: 'good' | 'warn' | 'bad' | 'info' }[] };
  /**
   * Ses stats de match de la saison (plugin 0.19.0), chacune placée face aux joueurs de la même ligne chez nous :
   * `rank` de 0 (moins bon que tous les nôtres) à 1 (meilleur que tous), null sans comparaison possible.
   */
  data: { minutes: string; rows: { label: string; value: string; rank: number | null; tone: 'good' | 'bad' | 'info' }[] } | null;
  attrs: { group: string; rows: { label: string; a: number; b: number | null; key: boolean }[] }[];
}

const MAX_DUEL = 12;
const PCT_STATS = new Set<string>(['passPct', 'tacklePct', 'headerPct', 'savePct', 'shotsOnTargetPct', 'crossPct']);

export interface RecruitInput {
  engine: TacticEngine;
  project: Project;
  targets: StoredTarget[];
  squad: FmPlayer[];
  /** Lignes de la culture du club (`clubIdentity`). */
  culture: string[];
  /** Nationalités vues dans l'effectif, telles que le jeu les écrit (pour reconnaître une ligne de nationalité). */
  known?: string[];
  /** Budget de transfert restant, s'il est connu. */
  budget: number | null;
  /** Stats de match de l'effectif (dernier relevé qui en contient), pour situer celles des cibles. */
  squadStats?: Map<string, PlayerStats>;
  lang?: string;
}

export const MAX_RECRUITS = 14;

/** Un poste du onze vu par le recrutement : ce que vaut le titulaire, s'il a une doublure, et la meilleure piste suivie. */
export interface RecruitNeed {
  pos: string;
  /** Titulaire (nom de famille), vide si le poste est vacant. */
  name: string;
  /** Sa note dans le rôle, en clair ; vide si inconnue. */
  fit: string;
  /** Écart à la moyenne du onze, signé (« −1,3 »). */
  gap: string;
  tone: 'good' | 'warn' | 'bad';
  /** Rang d'urgence (1 = à renforcer d'abord), 0 si le poste tient. */
  prio: number;
  /** « Doublure : X 10,2 » ou « Pas de doublure ». */
  backup: string;
  backupTone: 'info' | 'bad';
  /** La meilleure piste de la liste pour ce poste : son gain sur le titulaire. */
  lead: { id: string; name: string; gain: string; tone: 'good' | 'warn' | 'bad' } | null;
}

type Slot0 = Project['slots'][number];
interface Seat {
  sl: Slot0;
  /** Le meilleur joueur disponible qu'on peut mettre à ce poste, et sa note dans le rôle. */
  player: FmPlayer | null;
  fit: number | null;
  /** Le suivant au poste. */
  bk: { player: FmPlayer; fit: number } | null;
}
const SEAT_MARGIN = 0.25;

/**
 * Le onze réel du recrutement : à chaque poste du projet, le meilleur joueur disponible (le titulaire du projet, ou
 * un autre joueur non blessé s'il y fait mieux ; chacun ne tient qu'un poste, le plus gros écart d'abord), puis sa
 * doublure. Toute l'analyse d'une cible se fait contre ce joueur-là : un seul point de comparaison sur tout l'écran.
 */
function seatsOf(engine: TacticEngine, project: Project, squad: FmPlayer[]): { seats: Seat[]; avg: number | null; fitAt: (pl: FmPlayer, sl: Slot0) => number | null } {
  const fitAt = (pl: FmPlayer, sl: Slot0) => {
    const x = engine.roleFit(pl, sl.ip, 'ip', sl.pos);
    const y = engine.roleFit(pl, sl.oop, 'oop', sl.pos);
    return x == null || y == null ? null : (x + y) / 2;
  };
  const starters = new Set(project.slots.flatMap((sl) => (sl.player ? [sl.player.id] : [])));
  const others = project.slots.map((sl) =>
    squad
      .filter((pl) => !starters.has(pl.id) && !pl.injury && pl.positions.includes(sl.pos))
      .flatMap((pl) => ((f) => (f == null ? [] : [{ player: pl, fit: f }]))(fitAt(pl, sl)))
      .sort((x, y) => y.fit - x.fit),
  );
  const used = new Set<unknown>();
  const held = new Map<number, { player: FmPlayer | null; fit: number | null }>();
  const lead = (i: number) => (others[i]![0]?.fit ?? -99) - (project.slots[i]!.fit ?? -99);
  for (const i of project.slots.map((_, k) => k).sort((x, y) => lead(y) - lead(x))) {
    const sl = project.slots[i]!;
    const top = others[i]!.find((o) => !used.has(o.player.id));
    if (top && (sl.fit == null || !sl.player || top.fit > sl.fit)) {
      used.add(top.player.id);
      held.set(i, { player: top.player, fit: top.fit });
    } else held.set(i, { player: sl.player ?? null, fit: sl.fit ?? null });
  }
  const seats = project.slots.map((sl, i): Seat => {
    const h = held.get(i)!;
    const rest = [
      ...others[i]!.filter((o) => !used.has(o.player.id)),
      ...(sl.player && sl.fit != null && h.player?.id !== sl.player.id ? [{ player: sl.player, fit: sl.fit }] : []),
    ].sort((x, y) => y.fit - x.fit);
    return { sl, player: h.player, fit: h.fit, bk: rest[0] ?? null };
  });
  const levels = seats.flatMap((x) => (x.fit == null ? [] : [x.fit]));
  return { seats, avg: levels.length ? levels.reduce((x, y) => x + y, 0) / levels.length : null, fitAt };
}

/** Chaque cible jugée contre ce onze réel : titulaire, doublure ou rien, au poste où elle apporte le plus. */
function judgeTargets<T extends FmPlayer>(targets: T[], seats: Seat[], fitAt: (pl: FmPlayer, sl: Slot0) => number | null) {
  const RANK = { starter: 2, backup: 1, none: 0 } as const;
  return targets
    .map((target) => {
      let best: { seat: Seat; slot: Slot0; fit: number; gain: number; verdict: 'starter' | 'backup' | 'none'; over: FmPlayer | null } | null = null;
      for (const seat of seats) {
        if (!target.positions.includes(seat.sl.pos)) continue;
        const fit = fitAt(target, seat.sl);
        if (fit == null) continue;
        const gain = fit - (seat.fit ?? 0);
        const cand =
          !seat.player || gain >= SEAT_MARGIN
            ? { seat, slot: seat.sl, fit, gain, verdict: 'starter' as const, over: seat.player }
            : !seat.bk || fit - seat.bk.fit >= SEAT_MARGIN
              ? { seat, slot: seat.sl, fit, gain, verdict: 'backup' as const, over: seat.bk?.player ?? null }
              : { seat, slot: seat.sl, fit, gain, verdict: 'none' as const, over: seat.player };
        if (!best || RANK[cand.verdict] > RANK[best.verdict] || (cand.verdict === best.verdict && cand.gain > best.gain)) best = cand;
      }
      return { target, best };
    })
    .sort((a, b) => (b.best ? RANK[b.best.verdict] : -1) - (a.best ? RANK[a.best.verdict] : -1) || (b.best?.gain ?? -99) - (a.best?.gain ?? -99));
}

/** Les besoins du onze, du gardien à l'attaque, et la phrase qui dit par où commencer. */
export function recruitNeeds(t: TFunction, input: RecruitInput): { lead: string; items: RecruitNeed[] } {
  const { engine, project, squad, lang } = input;
  const n1 = new Intl.NumberFormat(lang, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
  const signed = (v: number) => `${v >= 0 ? '+' : '−'}${n1.format(Math.abs(v))}`;
  const last = (name: string) => name.trim().split(/\s+/).slice(-1)[0] ?? name;
  const { seats, avg, fitAt } = seatsOf(engine, project, squad);
  const judged = input.targets.filter((p) => !p.dismissed && Object.keys(p.attributes).length);
  const shown = judgeTargets(judged, seats, fitAt).slice(0, MAX_RECRUITS);
  const raw = seats.map((seat) => {
    const h = { name: seat.player?.name ?? '', fit: seat.fit };
    const bk = seat.bk ? { name: seat.bk.player.name, fit: seat.bk.fit } : null;
    let best: { id: string; name: string; fit: number } | null = null;
    for (const r of shown) if (r.best && r.best.seat === seat && (!best || r.best.fit > best.fit)) best = { id: String(r.target.id), name: r.target.name, fit: r.best.fit };
    const gap = h.fit != null && avg != null ? h.fit - avg : null;
    const thin = !bk || (h.fit != null && bk.fit < h.fit - 2);
    const tone: RecruitNeed['tone'] = !h.name || (gap != null && gap <= -0.75) ? 'bad' : (gap != null && gap <= -0.25) || thin ? 'warn' : 'good';
    const gain = best && h.fit != null ? best.fit - h.fit : best ? best.fit : null;
    return { sl: seat.sl, h, bk, best, gap, thin, tone, gain };
  });
  // L'urgence : poste vacant, puis les plus loin sous la moyenne du onze ; à écart égal, celui qui n'a pas de doublure.
  const urgent = raw
    .filter((r) => r.tone !== 'good')
    .sort((a, b) => Number(!!a.h.name) - Number(!!b.h.name) || (a.gap ?? 0) - (b.gap ?? 0) || Number(b.thin) - Number(a.thin));
  const items = [...raw]
    .sort((a, b) => b.sl.y - a.sl.y || a.sl.x - b.sl.x)
    .map((r): RecruitNeed => ({
      pos: POS_LABEL[r.sl.pos],
      name: r.h.name ? last(r.h.name) : '',
      fit: r.h.fit != null ? n1.format(r.h.fit) : '',
      gap: r.gap != null ? signed(r.gap) : '',
      tone: r.tone,
      prio: urgent.indexOf(r) + 1,
      backup: r.bk ? t('ingameToday.recruit.needs.backup', { name: last(r.bk.name), fit: n1.format(r.bk.fit) }) : t('ingameToday.recruit.needs.noBackup'),
      backupTone: r.thin ? 'bad' : 'info',
      lead: r.best && r.gain != null ? { id: r.best.id, name: last(r.best.name), gain: signed(r.gain), tone: r.gain >= 0.5 ? 'good' : r.gain >= 0 ? 'warn' : 'bad' } : null,
    }));
  const first = urgent[0];
  const lead = !first
    ? t('ingameToday.recruit.needs.leadNone')
    : t(`ingameToday.recruit.needs.${!first.best ? 'leadEmpty' : (first.gain ?? 0) >= 0.5 ? 'leadGood' : 'leadWeak'}`, {
        pos: POS_LABEL[first.sl.pos],
        name: first.h.name ? last(first.h.name) : t('ingameToday.recruit.needs.vacant'),
        fit: first.h.fit != null ? n1.format(first.h.fit) : '?',
        target: first.best?.name ?? '',
        gain: first.gain != null ? signed(first.gain) : '',
      });
  return { lead, items };
}

export function recruitLines(t: TFunction, input: RecruitInput): RecruitLine[] {
  const { engine, project, squad, culture, budget, lang } = input;
  const n1 = new Intl.NumberFormat(lang, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
  const signed = (v: number) => `${v >= 0 ? '+' : '−'}${n1.format(Math.abs(v))}`;
  const money = new Intl.NumberFormat(lang, { notation: 'compact', maximumFractionDigits: 1 });
  const known = [...(input.known ?? []), ...input.targets.flatMap((p) => (p.nationality ? [p.nationality] : []))];
  const live = input.targets.filter((p) => !p.dismissed);
  const judged = live.filter((p) => Object.keys(p.attributes).length);
  const unknown = live.filter((p) => !Object.keys(p.attributes).length);
  const { seats, avg: seatAvg, fitAt: seatFit } = seatsOf(engine, project, squad);
  const rows = [...judgeTargets(judged, seats, seatFit), ...unknown.map((target) => ({ target, best: null }))].slice(0, MAX_RECRUITS);
  // Le niveau d'un joueur dans le projet : sa note de rôle (sur 20) au poste du onze. Sert à dire ce que vaut une cible
  // face au groupe, et si son prix est juste : valeur ~ note et âge, ajustée sur l'effectif et les cibles chiffrés.
  const fitAt = (pl: FmPlayer, sl: Project['slots'][number]) => {
    const x = engine.roleFit(pl, sl.ip, 'ip', sl.pos);
    const y = engine.roleFit(pl, sl.oop, 'oop', sl.pos);
    return x == null || y == null ? null : (x + y) / 2;
  };
  const bestFit = (pl: FmPlayer) => {
    let m: number | null = null;
    for (const sl of project.slots) {
      if (!pl.positions.includes(sl.pos)) continue;
      const f = fitAt(pl, sl);
      if (f != null && (m == null || f > m)) m = f;
    }
    return m;
  };
  const xiAvg = seatAvg;
  const priced = [
    ...squad.map((pl) => ({ ca: bestFit(pl), age: pl.age, valueRaw: pl.value })),
    ...rows.map(({ target, best }) => ({ ca: best?.fit ?? null, age: target.age, valueRaw: (target as StoredTarget).value })),
  ].flatMap((r) => (r.ca == null ? [] : [{ ca: r.ca, age: r.age, valueRaw: r.valueRaw }]));
  const market = valueModel(priced);
  // Rang de chaque cible parmi les joueurs suivis qui joueraient au même poste du onze.
  const bySlot = new Map<unknown, number[]>();
  for (const r of rows) if (r.best) bySlot.set(r.best.slot, [...(bySlot.get(r.best.slot) ?? []), r.best.fit]);
  return rows.map(({ target, best }) => {
    const p = target as StoredTarget;
    const hasAttrs = Object.keys(p.attributes).length > 0;
    const compat = hasAttrs ? projectCompat(engine, project, p) : null;
    const pos = best ? POS_LABEL[best.slot.pos] : (p.positions[0] ? POS_LABEL[p.positions[0]] : '');
    const fit = best ? n1.format(best.fit) : '';
    let tone: RecruitLine['tone'] = 'info';
    let verdict = t('ingameToday.recruit.verdict.unknown');
    let line = t('ingameToday.recruit.line.unknown');
    if (best?.verdict === 'starter') {
      tone = 'good';
      verdict = t('ingameToday.recruit.verdict.starter');
      line = best.over ? t('ingameToday.recruit.line.starter', { pos, fit, gain: signed(best.gain), over: best.over.name }) : t('ingameToday.recruit.line.starterFree', { pos, fit });
    } else if (best?.verdict === 'backup') {
      tone = 'info';
      verdict = t('ingameToday.recruit.verdict.backup');
      line = best.over ? t('ingameToday.recruit.line.backup', { pos, fit, over: best.over.name }) : t('ingameToday.recruit.line.backupFree', { pos, fit });
    } else if (best) {
      tone = 'warn';
      verdict = t('ingameToday.recruit.verdict.none');
      line = best.over ? t('ingameToday.recruit.line.none', { pos, fit, gain: signed(best.gain), over: best.over.name }) : t('ingameToday.recruit.line.noneFree', { pos, fit });
    } else if (hasAttrs) {
      tone = 'bad';
      verdict = t('ingameToday.recruit.verdict.none');
      line = t('ingameToday.recruit.line.noPosition');
    }
    const g = compat && !compat.noPosition ? compat.grade : null;
    // Le duel : contre le titulaire du poste (à défaut la doublure qu'il devancerait), sur les qualités qui pèsent le plus dans le rôle.
    const rival = best ? (best.seat.player ?? best.over) : null;
    let duel: RecruitLine['duel'] = null;
    const keyAttrs = new Set<string>();
    if (best && rival && rival.id !== p.id) {
      const weights: Record<string, number> = {};
      for (const code of [best.slot.ip, best.slot.oop]) {
        const role = engine.ref.roles.find((r) => r.code === code);
        for (const [k, w] of Object.entries((code === best.slot.oop && role?.weightsOOP) || role?.weights || {})) weights[attrKey(k)] = Math.max(weights[attrKey(k)] ?? 0, w);
      }
      for (const k of Object.keys(weights)) keyAttrs.add(k);
      const rowsD = Object.entries(weights)
        .sort((x, y) => y[1] - x[1])
        .flatMap(([k]) => {
          const a = attrOf(p, k);
          const b = attrOf(rival, k);
          return a == null || b == null ? [] : [{ key: k, label: t(`fm.attr.${k}`, { defaultValue: k }), a: Math.round(a), b: Math.round(b) }];
        })
        .slice(0, MAX_DUEL);
      if (rowsD.length >= 3) {
        const won = rowsD.filter((r) => r.a > r.b).length;
        const lost = rowsD.filter((r) => r.a < r.b).length;
        const gap = [...rowsD].sort((x, y) => Math.abs(y.a - y.b) - Math.abs(x.a - x.b))[0]!;
        duel = {
          over: rival.name,
          overId: String(rival.id),
          overSub: best.seat.player ? t('ingameToday.recruit.duel.starter') : t('ingameToday.recruit.duel.backup'),
          rows: rowsD.map(({ label, a, b }) => ({ label, a, b })),
          won,
          lost,
          summary:
            gap.a === gap.b
              ? t('ingameToday.recruit.duel.even', { won, lost })
              : t('ingameToday.recruit.duel.summary', { won, lost, over: rival.name, attr: gap.label, a: gap.a, b: gap.b }),
        };
      }
    }
    const isGk = p.positions[0] === 'GB';
    const attrs: RecruitLine['attrs'] = hasAttrs
      ? ATTR_GROUPS.filter(([g]) => (isGk ? g !== 'technical' : g !== 'goalkeeping')).flatMap(([g, keys]) => {
          const rowsA = keys.flatMap((k) => {
            const a = attrOf(p, k);
            const b = rival && rival.id !== p.id ? attrOf(rival, k) : null;
            return a == null ? [] : [{ label: t(`fm.attr.${k}`, { defaultValue: k }), a: Math.round(a), b: b == null ? null : Math.round(b), key: keyAttrs.has(k) }];
          });
          return rowsA.length ? [{ group: t(`fm.attrGroup.${g}`), rows: rowsA }] : [];
        })
      : [];
    // La fiabilité : seulement ce qui est lu dans le jeu ; une ligne inconnue le dit, elle ne rassure pas.
    type Tone = RecruitLine['trust']['tone'];
    const avg = (keys: string[]) => {
      const v = keys.flatMap((k) => (attrOf(p, k) == null ? [] : [attrOf(p, k)!]));
      return v.length === keys.length ? v.reduce((x, y) => x + y, 0) / v.length : null;
    };
    const on20 = (v: number | null, good: number, low: number): [string, Tone] => (v == null ? [t('ingameToday.recruit.trust.unknown'), 'info'] : [`${n1.format(v)}/20`, v >= good ? 'good' : v < low ? 'bad' : 'warn']);
    const know = p.scout?.knowledge ?? null;
    const mind = personalityTone(p.personality);
    const serious = on20(avg(['Determination', 'WorkRate', 'Teamwork', 'Concentration']), 13, 10);
    const body = on20(avg(['NaturalFitness', 'Stamina']), 13, 10);
    const played: [string, Tone] = p.injury
      ? [p.injury, 'bad']
      : p.apps
        ? [t('ingameToday.recruit.trust.playedValue', { count: p.apps, rating: p.avgRating ? p.avgRating.toLocaleString(lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 }) : '–' }), p.avgRating == null ? 'info' : p.avgRating >= 7 ? 'good' : p.avgRating < 6.6 ? 'bad' : 'warn']
        : [t('ingameToday.recruit.trust.unknown'), 'info'];
    const trustRows: RecruitLine['trust']['rows'] = [
      { label: t('ingameToday.recruit.trust.knowledge'), value: know == null ? t('ingameToday.recruit.trust.unknown') : `${Math.round(know)} %`, tone: know == null ? 'info' : know >= 75 ? 'good' : know >= 40 ? 'warn' : 'bad' },
      { label: t('ingameToday.recruit.trust.personality'), value: p.personality ?? t('ingameToday.recruit.trust.unknown'), tone: !p.personality ? 'info' : mind === 'good' ? 'good' : mind === 'bad' ? 'bad' : 'warn' },
      { label: t('ingameToday.recruit.trust.serious'), value: serious[0], tone: serious[1] },
      { label: t('ingameToday.recruit.trust.body'), value: body[0], tone: body[1] },
      { label: t('ingameToday.recruit.trust.played'), value: played[0], tone: played[1] },
    ];
    const bad = trustRows.filter((r) => r.tone === 'bad').length;
    const good = trustRows.filter((r) => r.tone === 'good').length;
    const blind = trustRows.filter((r) => r.tone === 'info').length;
    const trust: RecruitLine['trust'] =
      blind >= 3
        ? { verdict: t('ingameToday.recruit.trust.verdict.blind'), tone: 'info', rows: trustRows }
        : bad >= 1
          ? { verdict: t('ingameToday.recruit.trust.verdict.risky'), tone: 'bad', rows: trustRows }
          : good >= 3
            ? { verdict: t('ingameToday.recruit.trust.verdict.reliable'), tone: 'good', rows: trustRows }
            : { verdict: t('ingameToday.recruit.trust.verdict.check'), tone: 'warn', rows: trustRows };
    // « Est-ce un bon coup ? » : rang au poste chez nous, écart au niveau du onze, prix face au niveau, âge.
    const worthRows: RecruitLine['worth']['rows'] = [];
    let levelTone: Tone = 'info';
    let ratio: number | null = null;
    if (best) {
      const mates = squad.filter((pl) => pl.positions.includes(best.slot.pos)).flatMap((pl) => (fitAt(pl, best.slot) == null ? [] : [fitAt(pl, best.slot)!]));
      const rank = 1 + mates.filter((f) => f > best.fit).length;
      levelTone = rank === 1 ? 'good' : rank === 2 ? 'warn' : 'bad';
      worthRows.push({ label: t('ingameToday.recruit.worth.rank'), value: t('ingameToday.recruit.worth.rankValue', { rank, total: mates.length + 1 }), tone: levelTone });
      if (xiAvg != null) {
        const d = best.fit - xiAvg;
        worthRows.push({ label: t('ingameToday.recruit.worth.xi'), value: t('ingameToday.recruit.worth.xiValue', { gap: signed(d), avg: n1.format(xiAvg) }), tone: d >= 0.25 ? 'good' : d > -0.75 ? 'warn' : 'bad' });
      }
      const v = typeof p.value === 'number' && p.value > 0 ? p.value : null;
      if (v != null && market.n > 0 && typeof p.age === 'number') {
        const fair = market.value(best.fit, p.age);
        ratio = v / fair;
        worthRows.push({ label: t('ingameToday.recruit.worth.price'), value: t('ingameToday.recruit.worth.priceValue', { v: money.format(v), fair: money.format(fair) }), tone: ratio <= 0.7 ? 'good' : ratio >= 1.4 ? 'bad' : 'warn' });
      } else {
        worthRows.push({ label: t('ingameToday.recruit.worth.price'), value: t('ingameToday.recruit.trust.unknown'), tone: 'info' });
      }
    }
    let fairText = '';
    if (best) {
      const peersT = bySlot.get(best.slot) ?? [];
      if (peersT.length > 1) {
        const rk = 1 + peersT.filter((f) => f > best.fit).length;
        worthRows.push({ label: t('ingameToday.recruit.worth.followed'), value: t('ingameToday.recruit.worth.rankValue', { rank: rk, total: peersT.length }), tone: rk === 1 ? 'good' : 'info' });
      }
      if (market.n > 0 && typeof p.age === 'number') fairText = money.format(market.value(best.fit, p.age));
    }
    if (typeof p.age === 'number') {
      const k = p.age <= 21 ? 'rising' : p.age <= 24 ? 'growing' : p.age <= 29 ? 'prime' : p.age <= 31 ? 'late' : 'old';
      worthRows.push({ label: t('ingameToday.recruit.worth.age'), value: t(`ingameToday.recruit.worth.ageValue.${k}`, { n: p.age }), tone: k === 'rising' || k === 'growing' ? 'good' : k === 'prime' ? 'info' : k === 'late' ? 'warn' : 'bad' });
    }
    const wk = !best ? 'unknown' : levelTone === 'bad' ? 'noBetter' : ratio != null && ratio <= 0.7 ? 'underrated' : ratio != null && ratio >= 1.4 ? 'pricey' : levelTone === 'good' ? 'good' : 'level';
    const worth: RecruitLine['worth'] = {
      verdict: t(`ingameToday.recruit.worth.verdict.${wk}`),
      tone: wk === 'underrated' || wk === 'good' ? 'good' : wk === 'noBetter' ? 'bad' : wk === 'unknown' ? 'info' : 'warn',
      fit,
      rows: worthRows,
    };
    // Ses stats de match, situées dans notre ligne : la donnée du terrain, pas seulement les attributs.
    let data: RecruitLine['data'] = null;
    const ms = p.matchStats;
    if (ms && (ms.minutes ?? 0) > 0 && p.line) {
      const enough = (ms.minutes ?? 0) >= MIN_STAT_MINUTES;
      const peers = squad.filter((pl) => !pl.team && pl.line === p.line).flatMap((pl) => {
        const st = input.squadStats?.get(pl.id);
        return st && (st.minutes ?? 0) >= MIN_STAT_MINUTES ? [st] : [];
      });
      const n2 = new Intl.NumberFormat(lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
      const rowsS = STAT_METRICS.filter((m) => m.lines.includes(p.line!) && ms[m.key] != null)
        .slice(0, 12)
        .map((m) => {
          const v = ms[m.key]!;
          const sc = (x: number) => (m.better === 'high' ? x : -x);
          const vals = peers.flatMap((st) => (st[m.key] == null ? [] : [st[m.key]!]));
          const rank = enough && vals.length >= 2 ? (vals.filter((x) => sc(x) < sc(v)).length + vals.filter((x) => sc(x) === sc(v)).length / 2) / vals.length : null;
          return {
            label: t(`fm.stats.col.${m.key}`),
            value: PCT_STATS.has(m.key) ? `${Math.round(v)} %` : n2.format(v),
            rank,
            tone: rank == null ? ('info' as const) : rank >= 0.75 ? ('good' as const) : rank <= 0.25 ? ('bad' as const) : ('info' as const),
          };
        });
      if (rowsS.length) data = { minutes: t('ingameToday.recruit.data.minutes', { n: Math.round(ms.minutes ?? 0) }), rows: rowsS };
    }
    // La conclusion : une seule consigne, la première règle qui s'applique.
    const priceNow = typeof p.value === 'number' && p.value > 0 ? p.value : null;
    const tooDear = priceNow != null && budget != null && priceNow > budget;
    const overName = best?.over?.name ?? '';
    const ck: string = !best
      ? 'unknown'
      : tooDear
        ? 'budget'
        : best.verdict === 'none' || (best.verdict !== 'starter' && levelTone === 'bad')
          ? 'pass'
          : ratio != null && ratio >= 1.4
            ? 'haggle'
            : trust.tone === 'bad' && (know == null || know < 50)
              ? 'watch'
              : best.verdict === 'starter'
                ? 'go'
                : (ratio != null && ratio <= 0.7) || (typeof p.age === 'number' && p.age <= 23)
                  ? 'bargain'
                  : 'depth';
    const call: RecruitLine['call'] = {
      label: t(`ingameToday.recruit.call.${ck}.label`),
      tone: ck === 'go' || ck === 'bargain' ? 'good' : ck === 'pass' || ck === 'budget' ? 'bad' : ck === 'unknown' || ck === 'depth' ? 'info' : 'warn',
      why: t(`ingameToday.recruit.call.${ck}.${(ck === 'pass' || ck === 'go') && !overName ? 'whyFree' : 'why'}`, {
        over: overName,
        v: priceNow != null ? money.format(priceNow) : '',
        fair: fairText,
        what: ((r) => (r ? `${r.label.toLowerCase()} : ${r.value}` : ''))(trustRows.find((r) => r.tone === 'bad')),
      }),
    };
    const pitch: RecruitLine['pitch'] = best ? { slots: project.slots.map((sl) => ({ x: Math.round(sl.x), y: Math.round(sl.y) })), at: project.slots.indexOf(best.slot), label: pos } : null;
    const nat = p.nationality ?? '';
    const chips = [
      typeof p.age === 'number' ? t('ingameToday.scout.age', { n: p.age }) : '',
      p.positionsLabel || p.positions.map((c) => POS_LABEL[c]).join(', '),
      p.club ?? t('ingameToday.scout.noClub'),
      nat ? nat.charAt(0).toUpperCase() + nat.slice(1) : '',
      p.contractEnd && /^\d{4}/.test(p.contractEnd) ? t('ingameToday.recruit.chip.contract', { year: p.contractEnd.slice(0, 4) }) : '',
      p.scout?.knowledgeText ? t('ingameToday.recruit.chip.knowledge', { text: p.scout.knowledgeText }) : '',
    ].filter(Boolean);
    const value = typeof p.value === 'number' && p.value > 0 ? p.value : null;
    const over = value != null && budget != null && value > budget;
    return {
      id: String(p.id),
      name: p.name,
      sub: [typeof p.age === 'number' ? t('ingameToday.scout.age', { n: p.age }) : '', p.club ?? t('ingameToday.scout.noClub')].filter(Boolean).join(' · '),
      pos,
      tone,
      verdict,
      line,
      grade: g?.letter ?? '',
      parts: g ? g.parts.map((x) => `${t(`fm.grade.${x.id}`)} ${x.score}`).join(' · ') : '',
      identity: identityCheck(culture, { age: p.age, nationality: p.nationality }, known).map((r) => ({
        ...r,
        note:
          r.kind === 'age' && typeof p.age === 'number'
            ? t('ingameToday.recruit.note.age', { n: p.age })
            : r.kind === 'nationality' && nat
              ? t('ingameToday.recruit.note.nationality', { nat })
              : t('ingameToday.recruit.note.other'),
      })),
      price: value != null ? (over ? t('ingameToday.recruit.overBudget', { v: money.format(value) }) : money.format(value)) : '',
      priceTone: over ? 'bad' : 'info',
      chips,
      duel,
      pitch,
      attrs,
      // Une ligne que le jeu n'a pas donnée n'apprend rien : elle compte dans le verdict, pas à l'écran.
      trust: { ...trust, rows: trust.rows.filter((r) => r.value !== t('ingameToday.recruit.trust.unknown')) },
      worth: { ...worth, rows: worth.rows.filter((r) => r.value !== t('ingameToday.recruit.trust.unknown')) },
      call,
      data,
      money: {
        share: value != null && budget != null && budget > 0 ? Math.min(1, value / budget) : null,
        budget: budget != null ? t('ingameToday.recruit.money.budget', { v: money.format(budget) }) : '',
        wage: typeof p.wage === 'number' && p.wage > 0 ? t('ingameToday.recruit.money.wage', { v: money.format(p.wage) }) : '',
      },
    };
  });
}
