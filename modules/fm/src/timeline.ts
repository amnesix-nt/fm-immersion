import { snapshotFixtures } from './fixtures';
import { matchResults, type Outcome } from './results';
import type { FmSnapshot } from './snapshot';
import { addDays } from './training';

/**
 * « Le Temps » (prototype du 19/12/2026) : la partie rangée sur une ligne de jours au lieu de menus. En colonnes les
 * jours (quelques-uns avant aujourd'hui, les semaines qui viennent), en lignes les matchs et chaque joueur. Tout vient
 * des instantanés : les matchs joués et les minutes de chacun (différence des cumuls, `matchResults`), le calendrier à
 * venir, l'état du jour. Rien n'est inventé : un jour sans instantané reste vide.
 */

export interface TimelineMatch {
  /** Rang du jour dans la fenêtre (0 = premier jour montré). */
  day: number;
  opponent: string | null;
  competition: string | null;
  home: boolean | null;
  /** Match joué : issue et score ; à venir : null. */
  outcome: Outcome | null;
  goalsFor: number | null;
  goalsAgainst: number | null;
  past: boolean;
}

export interface TimelinePlayer {
  id: string;
  name: string;
  num: number | null;
  pos: string;
  age: number | null;
  starter: boolean;
  condition: number | null;
  sharpness: number | null;
  /** Minutes jouées, match par match, dans la fenêtre. */
  minutes: { day: number; minutes: number; started: boolean }[];
  injury: string | null;
  /** Jour de la fenêtre où il revient de blessure (peut dépasser la fenêtre), sinon null. */
  backDay: number | null;
  contractEnd: string | null;
  apps: number | null;
  goals: number | null;
  avgRating: number | null;
}

export interface Timeline {
  /** Premier jour montré (ISO), nombre de jours et rang d'aujourd'hui. */
  start: string;
  days: number;
  today: number;
  matches: TimelineMatch[];
  players: TimelinePlayer[];
}

export interface TimelineOptions {
  /** Jours montrés avant aujourd'hui et après. */
  before?: number;
  after?: number;
  /** Lignes de joueurs au plus (l'écran n'a pas d'ascenseur). */
  maxPlayers?: number;
  /** Le onze prévu, dans l'ordre du terrain : ces joueurs viennent en tête. */
  starters?: string[];
}

const DAY_MS = 86_400_000;
const dayIndex = (start: string, iso: string) => Math.round((Date.parse(`${iso.slice(0, 10)}T00:00:00Z`) - Date.parse(`${start}T00:00:00Z`)) / DAY_MS);
const num = (v: unknown) => (typeof v === 'number' && Number.isFinite(v) ? v : null);
const text = (v: unknown) => (typeof v === 'string' && v.trim() ? v.trim() : null);
/** La blessure est un texte, ou un objet `{ description, returnDays }` selon la version du plugin. */
const injuryOf = (p: Record<string, unknown>) => {
  const o = p.injury && typeof p.injury === 'object' ? (p.injury as Record<string, unknown>) : null;
  return { label: o ? text(o.description) : text(p.injury), days: num(p.injuryReturnDays) ?? (o ? num(o.returnDays) : null) };
};

export function timelineOf(history: { gameDate: string; data: FmSnapshot }[], options: TimelineOptions = {}): Timeline | null {
  const last = history.at(-1);
  if (!last || !/^\d{4}-\d{2}-\d{2}/.test(last.gameDate)) return null;
  const before = options.before ?? 10;
  const after = options.after ?? 24;
  const todayIso = last.gameDate.slice(0, 10);
  const start = addDays(todayIso, -before);
  const days = before + after + 1;

  // Matchs joués dans la fenêtre (les amicaux aussi : ils ont pesé sur les jambes), puis ceux qui viennent.
  const matches: TimelineMatch[] = [];
  const minutes = new Map<string, TimelinePlayer['minutes']>();
  for (const r of matchResults(history)) {
    if (r.matches !== 1) continue;
    const day = dayIndex(start, r.played ?? r.date);
    if (day < 0 || day >= before) continue;
    matches.push({ day, opponent: r.opponent, competition: r.competition, home: r.home, outcome: r.outcome, goalsFor: r.goalsFor, goalsAgainst: r.goalsAgainst, past: true });
    for (const p of r.players) {
      if (p.minutes <= 0) continue;
      const list = minutes.get(p.id) ?? [];
      list.push({ day, minutes: Math.min(120, Math.round(p.minutes)), started: p.started });
      minutes.set(p.id, list);
    }
  }
  for (const f of snapshotFixtures(last.data)) {
    const day = dayIndex(start, f.date);
    if (day < before || day >= days) continue;
    matches.push({ day, opponent: f.opponent, competition: f.competition, home: f.home, outcome: null, goalsFor: null, goalsAgainst: null, past: false });
  }
  matches.sort((a, b) => a.day - b.day);

  const order = new Map((options.starters ?? []).map((id, i) => [String(id), i]));
  const players = last.data.players
    .map((raw): TimelinePlayer => {
      const p = raw as Record<string, unknown>;
      const id = String(p.id);
      const inj = injuryOf(p);
      const back = inj.days;
      return {
        id,
        name: text(p.name) ?? '',
        num: num(p.squadNumber),
        pos: text(p.bestPosition) ?? text(p.positionsText)?.split(',')[0]?.trim() ?? '',
        age: num(p.age),
        starter: order.has(id),
        condition: num(p.condition),
        sharpness: num(p.sharpness),
        minutes: minutes.get(id) ?? [],
        injury: inj.label,
        backDay: inj.label && back != null && back > 0 ? before + Math.round(back) : null,
        contractEnd: text(p.contractEnd)?.slice(0, 10) ?? null,
        apps: num(p.apps),
        goals: num(p.goals),
        avgRating: num(p.avgRating),
      };
    })
    .filter((p) => p.name)
    .sort((a, b) => {
      const ra = order.get(a.id) ?? 99;
      const rb = order.get(b.id) ?? 99;
      if (ra !== rb) return ra - rb;
      const ma = a.minutes.reduce((s, m) => s + m.minutes, 0);
      const mb = b.minutes.reduce((s, m) => s + m.minutes, 0);
      return mb - ma || (b.apps ?? 0) - (a.apps ?? 0) || a.name.localeCompare(b.name);
    })
    .slice(0, options.maxPlayers ?? 22);

  return { start, days, today: before, matches, players };
}
