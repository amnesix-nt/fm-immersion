import type { TFunction } from 'i18next';
import { matchStats, projectCompat, statsBoard, type FmPlayer, type FmSnapshot, type Project, type StatKey, type TacticEngine } from '@fm-immersion/module-fm';

/** Ton d'une case : bon ou mauvais par rapport aux joueurs de la même ligne, vide quand rien n'est à dire. */
export type SquadTone = 'good' | 'warn' | 'bad' | 'info' | '';
export interface SquadCell {
  t: string;
  tone: SquadTone;
}
/** Une ligne de l'écran Effectif de FM27 : le joueur, sa note de projet, puis une case par colonne. */
export interface SquadRow {
  id: string;
  name: string;
  pos: string;
  line: string;
  num: number;
  age: number;
  starter: boolean;
  grade: string;
  tone: SquadTone;
  note: string;
  cells: SquadCell[];
  /** Ce qu'il fait mieux et moins bien que sa ligne en match, en clair. */
  strong: string[];
  weak: string[];
  parts: string;
}

/** Colonnes de match, dans l'ordre de lecture : possession, création, finition, pressing, défense. */
const STAT_COLS: StatKey[] = ['passPct', 'progPass90', 'keyPass90', 'xgPer90', 'dribbles90', 'press90', 'tacklePct', 'interc90', 'headerPct', 'possLost90'];
const PCT: StatKey[] = ['passPct', 'tacklePct', 'headerPct', 'savePct', 'shotsOnTargetPct'];
const LINES = ['GB', 'DEF', 'MIL', 'ATT'];

export const SQUAD_COLS = ['cond', 'sharp', 'min', 'goals', 'rating', ...STAT_COLS] as const;

const num = (v: number, lang: string | undefined, digits: number) => v.toLocaleString(lang, { minimumFractionDigits: digits, maximumFractionDigits: digits });

/**
 * L'effectif en une table pour FM27 : tout le monde d'un coup, la donnée d'abord. Chaque stat de match est colorée
 * par le rang du joueur dans sa ligne (quart du haut : bon, quart du bas : mauvais), comme le Centre de données de
 * l'appli ; la note de projet de A à E dit s'il rentre dans la tactique.
 */
export function squadRows(
  t: TFunction,
  input: { engine: TacticEngine; project: Project | null; players: FmPlayer[]; snapshots: FmSnapshot[]; starters: string[]; numbers: Map<string, number>; lang?: string },
): SquadRow[] {
  const { engine, project, lang } = input;
  const first = input.players.filter((p) => !p.team);
  // Le relevé le plus récent qui contient des stats (le dernier peut être vide après une lecture ratée).
  let board = statsBoard(first, new Map());
  for (const snap of input.snapshots) {
    const m = matchStats(snap);
    if ([...m.values()].some((x) => (x.minutes ?? 0) > 0)) {
      board = statsBoard(first, m);
      break;
    }
  }
  const reports = new Map(board.players.map((r) => [r.player.id, r]));
  const starters = new Set(input.starters);
  const rows = first.map((p): SquadRow & { order: number } => {
    const r = reports.get(p.id);
    const compat = project && Object.keys(p.attributes).length ? projectCompat(engine, project, p) : null;
    const g = compat && !compat.noPosition ? compat.grade : null;
    const toneOf = (k: StatKey): SquadTone => {
      const mark = r?.marks[k];
      return !mark ? '' : mark.rank >= 0.75 ? 'good' : mark.rank <= 0.25 ? 'bad' : '';
    };
    const stat = (k: StatKey): SquadCell => {
      const v = r?.enough ? r.stats[k] : null;
      if (v == null) return { t: '–', tone: '' };
      return { t: PCT.includes(k) ? `${Math.round(v)} %` : num(v, lang, 2), tone: toneOf(k) };
    };
    const cond = p.condition != null ? Math.round(p.condition) : null;
    const sharp = p.sharpness != null ? Math.round(p.sharpness) : null;
    const cells: SquadCell[] = [
      cond == null ? { t: '–', tone: '' } : { t: `${cond} %`, tone: cond < 80 ? 'bad' : cond < 90 ? 'warn' : 'good' },
      sharp == null ? { t: '–', tone: '' } : { t: `${sharp} %`, tone: sharp < 60 ? 'bad' : sharp < 80 ? 'warn' : 'good' },
      { t: r?.minutes ? String(Math.round(r.minutes)) : '–', tone: '' },
      { t: p.goals ? String(p.goals) : '–', tone: '' },
      p.avgRating ? { t: num(p.avgRating, lang, 2), tone: p.avgRating >= 7.2 ? 'good' : p.avgRating < 6.6 ? 'bad' : '' } : { t: '–', tone: '' },
      ...STAT_COLS.map(stat),
    ];
    const note = p.injury ? p.injury : p.suspension ? t('ingameToday.squad.suspended') : '';
    const letter = g?.letter ?? '';
    return {
      id: String(p.id),
      name: p.name,
      pos: p.positionsLabel,
      line: p.line ?? '',
      num: input.numbers.get(String(p.id)) ?? 0,
      age: p.age ?? 0,
      starter: starters.has(String(p.id)),
      grade: letter,
      tone: p.injury || p.suspension ? 'bad' : letter === 'A' || letter === 'B' ? 'good' : letter === 'C' ? 'warn' : letter ? 'bad' : 'info',
      note,
      cells,
      strong: (r?.strengths ?? []).map((m) => t(`fm.stats.col.${m.key}`)),
      weak: (r?.weaknesses ?? []).map((m) => t(`fm.stats.col.${m.key}`)),
      parts: g ? g.parts.map((x) => `${t(`fm.grade.${x.id}`)} ${x.score}`).join(' · ') : '',
      order: (LINES.indexOf(p.line ?? '') + 1 || 9) * 1000 - (starters.has(String(p.id)) ? 500 : 0) - (g?.score ?? 0),
    };
  });
  return rows.sort((a, b) => a.order - b.order).map(({ order: _order, ...row }) => row);
}
