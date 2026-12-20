import { breakingNews, gazetteIssues, nextMatchOf, timelineOf, watchAlerts, type BreakingNews, type GazetteIssue, type NextMatch, type TargetRecord, type WatchSignal } from '@fm-immersion/module-fm';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { invoke } from '@tauri-apps/api/core';
import type { TFunction } from 'i18next';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCareer, useCareerStore, type BriefLine, type XiLine } from './career';
import { fmData } from './data';
import { useHistory } from './fm-cache';
import { useFmFolder } from './fm-sync';
import { breakingText } from './breaking-page';
import { storyText } from './gazette-text';
import { inGameTime, type InGameTime } from './time-ingame';
import type { RecruitLine, RecruitNeed } from './recruit-ingame';
import { SQUAD_COLS, type SquadRow } from './squad-ingame';
import type { TacticBoard } from './tactic-ingame';

/**
 * Accueil FM Immersion dans FM27 (skin « Jour de match », plugin 0.10.0) : FM Immersion dépose dans le dossier du plugin
 * (`fmimmersion-aujourdhui.json`, format fmi-aujourdhui/2) tout ce qu'il faut, déjà rédigé : le briefing de l'adjoint,
 * la gazette (une et articles), les dépêches récentes, l'avant-match et l'affiche du prochain match (`poster`, lu à
 * partir du plugin 0.10.0, ignoré avant) et le onze avec le verdict de l'adjoint (`squad`, plugin 0.11.0). Le plugin
 * l'affiche dans les écrans du jeu : « Jour de match » au centre du Portail, « Ton onze » en tête de l'Effectif. Rien
 * n'est envoyé au jeu, rien ne revient.
 */

/** Le panneau n'a pas d'ascenseur : il doit tenir à l'écran. Le plugin applique les mêmes bornes. */
const MAX_ITEMS = 8;
const MAX_OTHERS = 3;
const MAX_LEDE = 320;
const MAX_STORIES = 6;
const MAX_BODY = 420;
const MAX_BREAKING = 5;
/** Dépêches montrées : celles des trois dernières semaines de jeu. */
const BREAKING_DAYS = 21;

export interface InGameToday {
  format: 'fmi-aujourdhui/2';
  key: string;
  heading: string;
  sub: string;
  brief: { title: string; empty: string; items: { tone: BriefLine['tone']; text: string }[] };
  gazette: {
    label: string;
    title: string;
    lede: string;
    also: string;
    others: string[];
    /** Articles du numéro, une comprise, pour l'onglet Gazette (page par page). */
    stories: { title: string; body: string }[];
  } | null;
  breaking: { title: string; empty: string; items: { tag: string; title: string; body: string; date: string; tone: 'good' | 'bad' | 'info' }[] };
  match: { tag: string; headline: string; when: string; rows: { label: string; value: string }[]; threat: string } | null;
  /** Affiche de l'accueil : les deux clubs (le nôtre en ambre), les étiquettes et les deux hommes du match. */
  poster: {
    top: string;
    bottom: string;
    mine: 'top' | 'bottom';
    chips: string[];
    us: InGameFace | null;
    them: InGameFace | null;
  } | null;
  /** Le onze du prochain match pour l'écran Effectif du jeu (plugin 0.11.0) : portraits et verdict de l'adjoint ; numéro de maillot pour le plugin 0.12.0. */
  squad: { title: string; players: { pos: string; name: string; line: string; tone: XiLine['tone']; face: string; num: number }[] } | null;
  /** Le repérage pour l'écran Recrutement du jeu (plugin 0.12.0) : les joueurs suivis, ceux qui bougent d'abord. */
  scout: { title: string; players: InGameScout[] } | null;
  /** « Le Temps » (plugin 0.13.0) : la partie sur une ligne de jours, voir `time-ingame.ts`. Ignoré par les plugins plus anciens. */
  time?: InGameTime | null;
  /** « Rentre-t-il chez nous ? » (plugin 0.14.0) : les joueurs suivis jugés pour le projet et l'identité du club, voir `recruit-ingame.ts`. */
  /** L'écran Effectif de FM27 : tout l'effectif en table, la donnée d'abord (plugin 0.16.0). */
  effectif?: { title: string; lead: string; cols: string[]; rows: (SquadRow & { face: string })[]; ui: { player: string; grade: string; strong: string; weak: string; game: string; back: string; starter: string; adjoint: string; legend: string } } | null;
  /** « Ta tactique, jugée sur ce qu'elle produit » (plugin 0.22.0) : l'écran Tactiques de FM27, voir `tactic-ingame.ts`. */
  tactic?: (Omit<TacticBoard, 'slots'> & { slots: (TacticBoard['slots'][number] & { face: string })[]; ui: { title: string; todo: string; todoNone: string; more: string; proofs: string; gauges: string; xi: string; gaps: string; gapsNone: string; opp: string; oppNone: string; orders: string; game: string; back: string; adjoint: string; matches: string; tactics: string; balance: string; areas: string; reads: string; withBall: string; without: string; sub: string; noSub: string; missing: string; level: string; cols: { opp: string; xg: string; shots: string; poss: string; ppm: string }; bench: string; replace: string; tagBench: string; tagOut: string; lineReading: string; lineSent: string; lineSame: string; lineFailed: string; lineUnknown: string; drag: string; lineLater: string; cond: string; sharp: string; risk: string; tiredLow: string; tiredMid: string; tiredHigh: string } }) | null;
  recruit?: { title: string; lead: string; /** Couleur du club la plus vive (#RRGGBB), pour le halo derrière le joueur ; vide si elle n'est pas lue. */ tint: string; cultureTitle: string; culture: string[]; /** Les besoins du onze (plugin 0.21.0). */ needs?: { title: string; lead: string; none: string; items: RecruitNeed[] }; players: (RecruitLine & { face: string; overFace: string })[]; ui: { fits: string; identity: string; price: string; game: string; back: string; empty: string; duel: string; target: string; pitch: string; money: string; next: string; list: string; yes: string; no: string; adjoint: string; grade: string; watch?: string; unwatch?: string; watched?: string; reject?: string; trust: string; worth: string; kLevel: string; kWorth: string; kTrust: string; kIdentity: string; kProject: string; data: string; dataNone: string } } | null;
  ui: {
    close: string;
    hint: string;
    tabs: { today: string; home: string; gazette: string; breaking: string; match: string };
    wire: string;
    gameView: string;
    prev: string;
    next: string;
    page: string;
    gazetteEmpty: string;
    matchEmpty: string;
  };
}

/** Un homme du match : `face` est le chemin de sa photo sur le PC (pack de visages), vide sans photo. */
export interface InGameFace {
  label: string;
  name: string;
  line: string;
  face: string;
}

/** La couleur la plus vive du club (`custom.club.couleur1..3`, « RGBA(0, 88, 152, 255) »), en #RRGGBB ; vide si rien n'est lu. */
export function clubTint(club: unknown): string {
  let best = '';
  let bestSat = 0.15;
  for (const k of ['couleur1', 'couleur2', 'couleur3']) {
    const m = /(\d+)\D+(\d+)\D+(\d+)/.exec(String((club as Record<string, unknown> | null | undefined)?.[k] ?? ''));
    if (!m) continue;
    const [r, g, b] = [Number(m[1]), Number(m[2]), Number(m[3])].map((v) => Math.min(255, v)) as [number, number, number];
    const max = Math.max(r, g, b);
    const sat = max ? (max - Math.min(r, g, b)) / max : 0;
    if (sat > bestSat && max > 60) {
      bestSat = sat;
      best = `#${[r, g, b].map((v) => v.toString(16).padStart(2, '0')).join('')}`;
    }
  }
  return best;
}

const clip = (s: string, n: number) => (s.length > n ? `${s.slice(0, n - 1).trimEnd()}…` : s);

const dateLabel = (iso: string, lang?: string) =>
  /^\d{4}-\d{2}-\d{2}/.test(iso) ? new Intl.DateTimeFormat(lang, { dateStyle: 'full', timeZone: 'UTC' }).format(new Date(`${iso.slice(0, 10)}T00:00:00Z`)) : '';

const flat = (s: string) => s.replace(/\s+/g, ' ').trim();

const breakingTone = (n: BreakingNews): 'good' | 'bad' | 'info' => (n.kind === 'signing' ? 'good' : n.kind === 'injury' ? 'bad' : 'info');

/** Avant-match : adversaire, lieu, échéance et rapport du jeu, en lignes « étiquette : valeur ». */
function matchBlock(t: TFunction, m: NextMatch | null): InGameToday['match'] {
  if (!m) return null;
  const rank = (n: number) => (n === 1 ? t('bigmatch.rank1') : t('bigmatch.rank', { n }));
  const rows: { label: string; value: string }[] = [];
  if (m.competition) rows.push({ label: t('ingameToday.match.competition'), value: m.competition });
  if (m.home != null) rows.push({ label: t('ingameToday.match.venue'), value: m.home ? t('ingameToday.match.home') : t('ingameToday.match.away') });
  if (m.position && m.opponentPosition)
    rows.push({ label: t('ingameToday.match.table'), value: t('ingameToday.match.tableValue', { us: rank(m.position), them: rank(m.opponentPosition) }) });
  if (m.opponentManager) rows.push({ label: t('ingameToday.match.manager'), value: m.opponentManager });
  if (m.ourScorer) rows.push({ label: t('ingameToday.match.ourScorer'), value: `${m.ourScorer.name} (${t('bigmatch.ourScorer', { count: m.ourScorer.goals })})` });
  if (m.theirScorer)
    rows.push({
      label: t('ingameToday.match.theirScorer'),
      value: m.theirScorer.goals != null ? `${m.theirScorer.name} (${t('bigmatch.theirScorer', { count: m.theirScorer.goals })})` : m.theirScorer.name,
    });
  return {
    tag: m.kind ? t(`bigmatch.tag.${m.kind}`) : m.friendly ? t('ingameToday.match.friendly') : t('ingameToday.match.next'),
    headline: m.home === false ? `${m.opponent} – ${m.club}` : `${m.club} – ${m.opponent}`,
    when: m.inDays === 0 ? t('bigmatch.today') : t('bigmatch.inDays', { count: m.inDays }),
    rows,
    threat: m.threat ?? '',
  };
}

/** L'affiche : l'équipe qui reçoit en haut, étiquettes courtes, notre buteur et le leur. */
function posterBlock(t: TFunction, m: NextMatch | null, ourFace: string): InGameToday['poster'] {
  if (!m) return null;
  const away = m.home === false;
  const rank = (n: number) => (n === 1 ? t('bigmatch.rank1') : t('bigmatch.rank', { n }));
  const chips: string[] = [];
  if (m.competition) chips.push(m.competition);
  if (m.home != null) chips.push(m.home ? t('ingameToday.match.home') : t('ingameToday.match.away'));
  if (m.position && m.opponentPosition) chips.push(t('ingameToday.match.tableValue', { us: rank(m.position), them: rank(m.opponentPosition) }));
  return {
    top: away ? m.opponent : m.club,
    bottom: away ? m.club : m.opponent,
    mine: away ? 'bottom' : 'top',
    chips,
    us: m.ourScorer
      ? { label: t('ingameToday.poster.us'), name: m.ourScorer.name, line: t('bigmatch.ourScorer', { count: m.ourScorer.goals }), face: ourFace }
      : null,
    them: m.theirScorer
      ? {
          label: t('ingameToday.poster.them'),
          name: m.theirScorer.name,
          line: m.theirScorer.goals != null ? t('bigmatch.theirScorer', { count: m.theirScorer.goals }) : '',
          face: '',
        }
      : null,
  };
}

/** Le panneau tel que le plugin l'affiche, dans la langue du joueur. */
export function inGameToday(
  t: TFunction,
  input: { saveId: string; gameDate: string; club: string; brief: BriefLine[]; issue: GazetteIssue | null; breaking?: BreakingNews[]; match?: NextMatch | null; ourFace?: string; xi?: XiLine[]; faces?: Record<string, string>; scout?: Omit<InGameScout, 'face'>[]; time?: InGameTime | null; recruit?: { culture: string[]; items: RecruitLine[]; needs?: { lead: string; items: RecruitNeed[] } }; squadTable?: SquadRow[]; tactic?: TacticBoard | null; tint?: string },
  lang?: string,
): InGameToday {
  const { issue } = input;
  let gazette: InGameToday['gazette'] = null;
  if (issue) {
    const une = storyText(t, issue.club, issue.headline, lang);
    gazette = {
      label: `${t('layout.today.gazette', { club: issue.club })} · ${t('gazette.issue', { number: issue.number })}`,
      title: issue.written?.title || une.title,
      lede: clip((issue.written?.article || une.body || '').replace(/\s+/g, ' ').trim(), MAX_LEDE),
      also: t('layout.today.also'),
      others: issue.stories
        .filter((x) => x !== issue.headline)
        .slice(0, MAX_OTHERS)
        .map((x) => storyText(t, issue.club, x, lang).title),
      stories: [issue.headline, ...issue.stories.filter((x) => x !== issue.headline)].slice(0, MAX_STORIES).map((x, i) => {
        const st = storyText(t, issue.club, x, lang);
        // La une garde l'article rédigé (par l'IA s'il y en a un), les autres leur texte calculé.
        const body = i === 0 ? issue.written?.article || st.body || '' : st.body || '';
        return { title: i === 0 ? (issue.written?.title || st.title) : st.title, body: clip(flat(body), MAX_BODY) };
      }),
    };
  }
  const since = input.gameDate.slice(0, 10);
  const cutoff = /^\d{4}-\d{2}-\d{2}$/.test(since) ? new Date(Date.parse(`${since}T00:00:00Z`) - BREAKING_DAYS * 86_400_000).toISOString().slice(0, 10) : '';
  const breaking = (input.breaking ?? [])
    .filter((n) => n.date.slice(0, 10) >= cutoff)
    .slice(0, MAX_BREAKING)
    .map((n) => {
      const b = breakingText(t, n, lang);
      return { tag: b.tag, title: b.title, body: clip(flat(`${b.body} ${b.weight}`), MAX_BODY), date: b.date, tone: breakingTone(n) };
    });
  const date = dateLabel(input.gameDate, lang);
  return {
    format: 'fmi-aujourdhui/2',
    key: `${input.saveId}|${input.gameDate}|${issue?.number ?? 0}`,
    heading: t('ingameToday.heading'),
    sub: [input.club, date].filter(Boolean).join(' · '),
    brief: {
      title: t('fm.brief.word'),
      empty: t('ingameToday.empty'),
      items: input.brief.slice(0, MAX_ITEMS).map((b) => ({ tone: b.tone, text: b.text })),
    },
    gazette,
    breaking: { title: t('ingameToday.tabs.breaking'), empty: t('ingameToday.breakingEmpty'), items: breaking },
    match: matchBlock(t, input.match ?? null),
    poster: posterBlock(t, input.match ?? null, input.ourFace ?? ''),
    squad: input.xi?.length
      ? { title: t('ingameToday.squad.title'), players: input.xi.slice(0, 11).map((x) => ({ pos: x.pos, name: x.name, line: x.line, tone: x.tone, face: input.faces?.[x.id] ?? '', num: x.num ?? 0 })) }
      : null,
    time: input.time ?? null,
    effectif: input.squadTable?.length
      ? {
          title: t('ingameToday.effectif.title'),
          lead: t('ingameToday.effectif.lead'),
          cols: SQUAD_COLS.map((k) => t(`ingameToday.effectif.cols.${k}`)),
          rows: input.squadTable.slice(0, 40).map((r) => ({ ...r, face: input.faces?.[r.id] ?? '' })),
          ui: {
            player: t('ingameToday.effectif.player'),
            grade: t('ingameToday.effectif.grade'),
            strong: t('ingameToday.effectif.strong'),
            weak: t('ingameToday.effectif.weak'),
            game: t('ingameToday.recruit.game'),
            back: t('ingameToday.effectif.back'),
            starter: t('ingameToday.effectif.starter'),
            adjoint: t('ingameToday.recruit.adjoint'),
            legend: t('ingameToday.effectif.legend'),
          },
        }
      : null,
    tactic: input.tactic
      ? {
          ...input.tactic,
          slots: input.tactic.slots.map((x) => ({ ...x, face: input.faces?.[x.id] ?? '' })),
          ui: {
            title: t('ingameToday.tactic.title'),
            todo: t('fm.tac.todo.title'),
            todoNone: t('fm.tac.todo.none'),
            more: t('ingameToday.tactic.more', { count: input.tactic.todoMore }),
            proofs: t('ingameToday.tactic.proofs'),
            gauges: t('ingameToday.tactic.gauges'),
            xi: t('ingameToday.tactic.xi'),
            gaps: t('ingameToday.tactic.gaps'),
            gapsNone: t('ingameToday.tactic.gapsNone'),
            opp: t('ingameToday.tactic.opp.title', { name: input.tactic.opp?.name ?? '' }),
            oppNone: t('fm.tac.adjust.none'),
            orders: t('ingameToday.tactic.opp.orders'),
            game: t('ingameToday.recruit.game'),
            back: t('ingameToday.tactic.back'),
            adjoint: t('ingameToday.recruit.adjoint'),
            matches: t('ingameToday.tactic.matches'),
            tactics: t('fm.tac.review.byTactic'),
            balance: t('fm.tac.balance'),
            areas: t('fm.eff.areas'),
            reads: t('fm.opp.adviceTitle'),
            withBall: t('fm.tac.phase.ip'),
            without: t('fm.tac.phase.oop'),
            sub: t('fm.gap.sub'),
            noSub: t('fm.depth.noSub'),
            missing: t('fm.gap.missing'),
            level: t('ingameToday.tactic.level'),
            bench: t('ingameToday.tactic.line.bench'),
            replace: t('ingameToday.tactic.line.replace'),
            tagBench: t('ingameToday.tactic.line.tagBench'),
            tagOut: t('ingameToday.tactic.line.tagOut'),
            lineReading: t('ingameToday.tactic.line.reading'),
            lineSent: t('ingameToday.tactic.line.sent'),
            lineSame: t('ingameToday.tactic.line.same'),
            lineFailed: t('ingameToday.tactic.line.failed'),
            lineUnknown: t('ingameToday.tactic.line.unknown'),
            drag: t('ingameToday.tactic.line.drag'),
            lineLater: t('ingameToday.tactic.line.later'),
            cond: t('ingameToday.tactic.line.cond'),
            sharp: t('ingameToday.tactic.line.sharp'),
            risk: t('ingameToday.tactic.line.risk'),
            tiredLow: t('ingameToday.tactic.line.tiredLow'),
            tiredMid: t('ingameToday.tactic.line.tiredMid'),
            tiredHigh: t('ingameToday.tactic.line.tiredHigh'),
            cols: { opp: t('ingameToday.tactic.cols.opp'), xg: 'xG', shots: t('ingameToday.tactic.cols.shots'), poss: t('ingameToday.tactic.kpi.possession'), ppm: t('fm.tac.review.col.ppm') },
          },
        }
      : null,
    scout: input.scout?.length ? { title: t('ingameToday.scout.title'), players: input.scout.map((p) => ({ ...p, face: input.faces?.[p.id] ?? '' })) } : null,
    recruit: input.recruit?.items.length
      ? {
          title: t('ingameToday.recruit.title'),
          lead: t('ingameToday.recruit.lead'),
          tint: input.tint ?? '',
          cultureTitle: t('ingameToday.recruit.culture'),
          culture: input.recruit.culture,
          needs: input.recruit.needs ? { title: t('ingameToday.recruit.needs.title'), lead: input.recruit.needs.lead, none: t('ingameToday.recruit.needs.none'), items: input.recruit.needs.items } : undefined,
          players: input.recruit.items.map((p) => ({ ...p, face: input.faces?.[p.id] ?? '', overFace: (p.duel && input.faces?.[p.duel.overId]) || '' })),
          ui: {
            fits: t('ingameToday.recruit.col.fits'),
            identity: t('ingameToday.recruit.col.identity'),
            price: t('ingameToday.recruit.col.price'),
            game: t('ingameToday.recruit.game'),
            back: t('ingameToday.recruit.back'),
            empty: t('ingameToday.recruit.empty'),
            duel: t('ingameToday.recruit.duel.title'),
            target: t('ingameToday.recruit.duel.target'),
            pitch: t('ingameToday.recruit.pitch'),
            money: t('ingameToday.recruit.money.title'),
            next: t('ingameToday.recruit.next'),
            list: t('ingameToday.recruit.list'),
            yes: t('ingameToday.recruit.stamp.yes'),
            no: t('ingameToday.recruit.stamp.no'),
            adjoint: t('ingameToday.recruit.adjoint'),
            watch: t('ingameToday.recruit.choice.watch'),
            unwatch: t('ingameToday.recruit.choice.unwatch'),
            watched: t('ingameToday.recruit.choice.watched'),
            reject: t('ingameToday.recruit.choice.reject'),
            trust: t('ingameToday.recruit.trust.title'),
            worth: t('ingameToday.recruit.worth.title'),
            kLevel: t('ingameToday.recruit.key.level'),
            kWorth: t('ingameToday.recruit.key.worth'),
            kTrust: t('ingameToday.recruit.key.trust'),
            kIdentity: t('ingameToday.recruit.key.identity'),
            kProject: t('ingameToday.recruit.key.project'),
            data: t('ingameToday.recruit.data.title'),
            dataNone: t('ingameToday.recruit.data.none'),
            grade: t('ingameToday.recruit.grade', { letter: '{0}' }),
          },
        }
      : null,
    ui: {
      close: t('ingameToday.close'),
      hint: t('ingameToday.hint'),
      wire: t('ingameToday.wire'),
      gameView: t('ingameToday.gameView'),
      tabs: { today: t('ingameToday.tabs.today'), home: t('ingameToday.tabs.home'), gazette: t('ingameToday.tabs.gazette'), breaking: t('ingameToday.tabs.breaking'), match: t('ingameToday.tabs.match') },
      prev: t('ingameToday.prev'),
      next: t('ingameToday.next'),
      page: t('ingameToday.page', { n: '{{n}}', total: '{{total}}' }),
      gazetteEmpty: t('ingameToday.gazetteEmpty'),
      matchEmpty: t('ingameToday.match.empty'),
    },
  };
}

export interface InGameScout {
  id: string;
  name: string;
  pos: string;
  /** Âge et club, sur une ligne (« 22 ans · Dinamo Brest »). */
  sub: string;
  /** Ce qui bouge chez lui, sinon sa valeur. */
  line: string;
  tone: 'bad' | 'warn' | 'info' | 'good';
  face: string;
}

const SCOUT_MAX = 10;
const SCOUT_TONE: Record<WatchSignal, InGameScout['tone']> = {
  priceDrop: 'good',
  preContract: 'good',
  free: 'good',
  listed: 'good',
  contractEnding: 'warn',
  ahead: 'warn',
  moved: 'info',
  stalled: 'bad',
};

/** Les joueurs suivis dans Mercato › Repérage, prêts pour le jeu : ceux qui ont un signal d'abord, dix au plus. */
export function scoutPlayers(t: TFunction, records: TargetRecord[], gameDate: string): Omit<InGameScout, 'face'>[] {
  const text = (v: unknown) => (typeof v === 'string' ? v.trim() : '');
  const alerts = new Map(watchAlerts(records, gameDate).map((a) => [a.record.playerId, a]));
  return records
    .filter((r) => !r.dismissed && (r.inList || alerts.has(r.playerId)))
    .map((r) => {
      const d = (r.data ?? {}) as Record<string, unknown>;
      const signal = alerts.get(r.playerId)?.signals[0];
      const pos = text(d.positionsText) || (Array.isArray(d.positions) ? text(d.positions[0]) : text(d.positions));
      const age = typeof d.age === 'number' ? t('ingameToday.scout.age', { n: d.age }) : '';
      return {
        id: r.playerId,
        name: r.name,
        pos: pos.split(/[,/]/)[0]!.trim().slice(0, 12),
        sub: [age, r.club ?? t('ingameToday.scout.noClub')].filter(Boolean).join(' · '),
        line: signal ? t(`ingameToday.scout.signal.${signal}`) : text(d.valueText) || t('ingameToday.scout.followed'),
        tone: signal ? SCOUT_TONE[signal] : ('info' as const),
        rank: signal ? 0 : 1,
        seen: r.lastSeen,
      };
    })
    .sort((a, b) => a.rank - b.rank || b.seen.localeCompare(a.seen) || a.name.localeCompare(b.name))
    .slice(0, SCOUT_MAX)
    .map(({ rank: _rank, seen: _seen, ...p }) => p);
}

/** Monté une fois pour toute l'appli : réécrit le panneau quand le briefing ou la gazette changent. */
const NO_BRIEF: BriefLine[] = [];
const NO_XI: XiLine[] = [];
const NO_FACES: Record<string, string> = {};
const NO_SCOUT: Omit<InGameScout, 'face'>[] = [];

/** Identifiants des joueurs rejetés dans FM27, tels que la base les garde (sans le « t » des cibles). */
export function rejectedIds(raw: string | null | undefined): string[] {
  if (!raw) return [];
  try {
    const o = JSON.parse(raw) as { format?: unknown; rejected?: unknown };
    if (o.format !== 'fmi-recrutement-choix/1' || !Array.isArray(o.rejected)) return [];
    return [...new Set(o.rejected.flatMap((x) => (typeof x === 'string' && /^t?\d{1,12}$/.test(x) ? [x.replace(/^t/, '')] : [])))].slice(0, 200);
  } catch {
    return [];
  }
}

export function useTodayInGame() {
  const { t, i18n } = useTranslation();
  const lang = i18n.resolvedLanguage;
  const { saveId } = useCareer();
  const folder = useFmFolder(saveId);
  const { data: history = [] } = useHistory(saveId);
  // Le briefing est calculé par l'accueil (`FmBriefing`), qui le range ici avec sa date de jeu.
  const brief = useCareerStore((s) => s.brief);
  const issues = useMemo(() => gazetteIssues(history), [history]);
  const issue = issues[0] ?? null;
  const breaking = useMemo(() => breakingNews(history), [history]);
  const last = history.at(-1);
  const match = useMemo(() => (last ? nextMatchOf(last.data) : null), [last]);
  // Photo de notre buteur : le plugin la lit lui-même, on ne lui donne que le chemin du fichier.
  const scorerId = match?.ourScorer?.id ?? '';
  const [face, setFace] = useState({ id: '', path: '' });
  useEffect(() => {
    if (!folder || !scorerId) return;
    let live = true;
    invoke<string | null>('fm_face_path', { folder, id: String(scorerId) })
      .then((path) => live && setFace({ id: scorerId, path: path ?? '' }))
      .catch(() => live && setFace({ id: scorerId, path: '' }));
    return () => {
      live = false;
    };
  }, [folder, scorerId]);
  const ourFace = face.id === scorerId ? face.path : '';
  // Le onze (rangé par la Feuille du jour) et la photo de chacun, pour l'écran Effectif du jeu.
  const xiState = useCareerStore((s) => s.xi);
  const xi = saveId && xiState.at.split('|')[0] === saveId ? xiState.items : NO_XI;
  // Les joueurs suivis (Mercato › Repérage), pour l'écran Recrutement du jeu.
  const scoutDate = last?.gameDate ?? '';
  const { data: targetRows } = useQuery({ queryKey: ['fm', saveId, 'targets', scoutDate], queryFn: () => fmData.targets(saveId!), enabled: !!saveId && !!scoutDate });
  const scout = useMemo(() => (targetRows && scoutDate ? scoutPlayers(t, targetRows, scoutDate) : NO_SCOUT), [t, targetRows, scoutDate]);
  // « Le Temps » : la ligne de jours, le onze prévu en tête.
  // Les joueurs rejetés dans FM27 (bouton « Rejeter » de l'écran Recrutement, plugin 0.22.0) sont écartés ici aussi.
  const qc = useQueryClient();
  const rowsRef = useRef(targetRows);
  rowsRef.current = targetRows;
  useEffect(() => {
    if (!folder || !saveId) return;
    let stop = false;
    const tick = async () => {
      try {
        const raw = await invoke<string | null>('fm_read_recruit_choices', { folder });
        const ids = rejectedIds(raw);
        const live = new Set((rowsRef.current ?? []).filter((r) => !r.dismissed).map((r) => r.playerId));
        const todo = ids.filter((id) => live.has(id));
        if (stop || !todo.length) return;
        for (const id of todo) await fmData.dismissTarget(saveId, id, true);
        await qc.invalidateQueries({ predicate: (q) => q.queryKey[0] === 'fm' && q.queryKey.includes('targets') });
      } catch (e) {
        console.warn('Choix de recrutement de FM27 :', e);
      }
    };
    void tick();
    const h = setInterval(tick, 5000);
    return () => {
      stop = true;
      clearInterval(h);
    };
  }, [folder, saveId, qc]);
  const recruitState = useCareerStore((s) => s.recruit);
  const recruit = saveId && recruitState.at.split('|')[0] === saveId ? recruitState : undefined;
  const squadState = useCareerStore((s) => s.squadTable);
  const squadTable = saveId && squadState.at.split('|')[0] === saveId ? squadState.rows : undefined;
  const tacticState = useCareerStore((s) => s.tactic);
  const tactic = saveId && tacticState.at.split('|')[0] === saveId ? tacticState.board : null;
  const starters = useMemo(() => xi.map((x) => x.id), [xi]);
  const timeline = useMemo(() => timelineOf(history, { starters }), [history, starters]);
  const xiIds = [...new Set([...xi.map((x) => x.id), ...(squadTable?.map((r) => r.id) ?? []), ...(tactic?.slots.flatMap((x) => (x.id ? [x.id] : [])) ?? []), ...scout.map((p) => p.id), ...(recruit?.items.flatMap((p) => (p.duel ? [p.id, p.duel.overId] : [p.id])) ?? []), ...(timeline?.players.map((p) => p.id) ?? [])])].join(',');
  const [faces, setFaces] = useState<{ ids: string; paths: Record<string, string> }>({ ids: '', paths: {} });
  useEffect(() => {
    if (!folder || !xiIds) return;
    let live = true;
    Promise.all(
      xiIds.split(',').map((id) =>
        // Les joueurs suivis portent un identifiant « t123 » : le pack de visages ne connaît que le numéro.
        invoke<string | null>('fm_face_path', { folder, id: id.replace(/^t(?=\d)/, '') })
          .then((path) => [id, path ?? ''] as const)
          .catch(() => [id, ''] as const),
      ),
    ).then((all) => live && setFaces({ ids: xiIds, paths: Object.fromEntries(all) }));
    return () => {
      live = false;
    };
  }, [folder, xiIds]);
  const xiFaces = faces.ids === xiIds ? faces.paths : NO_FACES;
  // Sans briefing du jour (Feuille du jour pas encore ouverte), on écrit quand même la date, la gazette, les dépêches et
  // l'avant-match du dernier relevé : FM27 ne doit jamais montrer une vieille partie.
  const [briefSave, briefDate] = brief.at.split('|');
  const fresh = !!saveId && briefSave === saveId && !!briefDate;
  const gameDate = fresh ? briefDate! : (last?.gameDate ?? '');
  const ready = !!saveId && !!gameDate;
  const items = fresh ? brief.items : NO_BRIEF;
  const time = useMemo(
    () => (timeline && last ? inGameTime(t, { timeline, snapshot: last.data, club: last.data.club ?? '', issues, faces: xiFaces }, lang) : null),
    [timeline, last, t, issues, xiFaces, lang],
  );
  const json = useMemo(
    () =>
      ready
        ? JSON.stringify(inGameToday(t, { saveId, gameDate, club: last?.data.club ?? issue?.club ?? '', brief: items, issue, breaking, match, ourFace, xi, faces: xiFaces, scout, time, recruit, squadTable, tactic, tint: clubTint((last?.data as { custom?: { club?: unknown } } | undefined)?.custom?.club) }, lang), null, 1)
        : undefined,
    [ready, t, saveId, gameDate, last, issue, items, breaking, match, ourFace, xi, xiFaces, scout, time, recruit, squadTable, tactic, lang],
  );
  const written = useRef<string | undefined>(undefined);
  useEffect(() => {
    if (!folder || json === undefined || json === written.current) return;
    invoke('fm_write_today', { folder, json })
      .then(() => (written.current = json))
      .catch((e) => console.warn('Panneau Aujourd’hui pour FM27 :', e));
  }, [folder, json]);
  useEffect(() => {
    written.current = undefined;
  }, [folder, saveId]);
}
