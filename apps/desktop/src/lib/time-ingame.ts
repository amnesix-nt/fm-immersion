import { leaguePosition, type FmSnapshot, type GazetteIssue, type Timeline } from '@fm-immersion/module-fm';
import type { TFunction } from 'i18next';

/**
 * « Le Temps » dans FM27 (prototype, plugin 0.13.0) : la ligne de jours de la partie, déjà rédigée dans la langue du
 * joueur, rangée dans le bloc `time` de `fmimmersion-aujourdhui.json`. Le plugin la dessine telle quelle : il ne calcule
 * rien et n'envoie rien au jeu. Tout ce qui est écrit ici vient des instantanés de la partie.
 */

export type TimeTone = 'good' | 'warn' | 'bad' | 'info';

export interface InGameTime {
  club: string;
  /** « mercredi 10 octobre 2029 · jour de match ». */
  date: string;
  days: number;
  today: number;
  /** Une étiquette par jour (« M 10 ») et le nom du mois là où il commence. */
  dayLabels: string[];
  months: { day: number; label: string }[];
  /** Samedis et dimanches, en fond léger. */
  weekend: number[];
  matches: { day: number; title: string; sub: string; tone: TimeTone | 'next' | 'future' }[];
  players: {
    id: string;
    num: number;
    name: string;
    pos: string;
    age: number;
    face: string;
    starter: boolean;
    /** Forme et rythme du jour (-1 : inconnu), puis les chiffres de la saison pour le tableau du onze. */
    cond: number;
    sharp: number;
    apps: number;
    goals: number;
    rating: string;
    mins: { day: number; min: number }[];
    /** Blessure : du jour `from` au jour `to` de la fenêtre. */
    out: { from: number; to: number } | null;
    note: string;
    tone: TimeTone;
  }[];
  lanes: { label: string; items: { day: number; text: string; tone: TimeTone; right?: boolean }[] }[];
  ui: {
    zooms: string[];
    zoomSoon: string;
    past: string;
    future: string;
    matches: string;
    moment: string;
    xi: string;
    decide: string;
    around: string;
    noMatch: string;
    noXi: string;
    cols: string[];
    go: { title: string; squad: string; tactics: string; recruitment: string; club: string; back: string; original: string; failed: string };
    readOnly: string;
  };
}

const iso = (start: string, day: number) => new Date(Date.parse(`${start}T00:00:00Z`) + day * 86_400_000);

export function inGameTime(
  t: TFunction,
  input: { timeline: Timeline; snapshot: FmSnapshot; club: string; issues: GazetteIssue[]; faces?: Record<string, string> },
  lang?: string,
): InGameTime {
  const { timeline: tl, snapshot } = input;
  const fmt = (o: Intl.DateTimeFormatOptions) => new Intl.DateTimeFormat(lang, { ...o, timeZone: 'UTC' });
  const short = fmt({ day: 'numeric', month: 'short', year: 'numeric' });
  const dayOf = (isoDate: string) => Math.round((Date.parse(`${isoDate.slice(0, 10)}T00:00:00Z`) - Date.parse(`${tl.start}T00:00:00Z`)) / 86_400_000);
  const last = tl.days - 1;

  const dayLabels: string[] = [];
  const months: InGameTime['months'] = [];
  const weekend: number[] = [];
  for (let d = 0; d < tl.days; d++) {
    const date = iso(tl.start, d);
    dayLabels.push(`${fmt({ weekday: 'narrow' }).format(date).toUpperCase()} ${date.getUTCDate()}`);
    if (d === 0 || date.getUTCDate() === 1) months.push({ day: d, label: fmt({ month: 'long', year: 'numeric' }).format(date) });
    if (date.getUTCDay() === 0 || date.getUTCDay() === 6) weekend.push(d);
  }

  const venue = (home: boolean | null) => (home == null ? '' : home ? t('ingameToday.match.home') : t('ingameToday.match.away'));
  let nextSeen = false;
  const matches = tl.matches.map((m): InGameTime['matches'][number] => {
    const sub = [venue(m.home), m.competition ?? ''].filter(Boolean).join(' · ');
    if (m.past) {
      const score = m.goalsFor != null && m.goalsAgainst != null ? `  ${m.goalsFor}-${m.goalsAgainst}` : '';
      return { day: m.day, title: `${m.opponent ?? '?'}${score}`, sub, tone: m.outcome === 'W' ? 'good' : m.outcome === 'L' ? 'bad' : 'warn' };
    }
    const tone = nextSeen ? 'future' : 'next';
    nextSeen = true;
    return { day: m.day, title: m.opponent ?? '?', sub, tone };
  });

  const topGoals = Math.max(0, ...tl.players.map((p) => p.goals ?? 0));
  const soon = iso(tl.start, tl.today + 270).toISOString().slice(0, 10);
  const players = tl.players.map((p): InGameTime['players'][number] => {
    let note = '';
    let tone: TimeTone = 'info';
    if (p.injury) {
      note = p.backDay != null ? t('ingameToday.time.note.back', { injury: p.injury, count: p.backDay - tl.today }) : p.injury;
      tone = 'bad';
    } else if (p.condition != null && p.condition < 80) {
      note = t('ingameToday.time.note.form', { n: Math.round(p.condition) });
      tone = 'warn';
    } else if (p.sharpness != null && p.sharpness < 60) {
      note = t('ingameToday.time.note.sharp', { n: Math.round(p.sharpness) });
      tone = p.starter ? 'bad' : 'info';
    } else if (p.contractEnd && p.contractEnd <= soon) {
      note = t('ingameToday.time.note.contract', { date: short.format(new Date(`${p.contractEnd}T00:00:00Z`)) });
      tone = 'warn';
    } else if (topGoals >= 3 && p.goals === topGoals && p.apps) {
      note = t('ingameToday.time.note.scorer', { goals: p.goals, apps: p.apps, rating: (p.avgRating ?? 0).toLocaleString(lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 }) });
      tone = 'good';
    }
    return {
      id: p.id,
      num: p.num ?? 0,
      name: p.name,
      pos: p.pos,
      age: p.age ?? 0,
      face: input.faces?.[p.id] ?? '',
      starter: p.starter,
      cond: p.condition != null ? Math.round(p.condition) : -1,
      sharp: p.sharpness != null ? Math.round(p.sharpness) : -1,
      apps: p.apps ?? 0,
      goals: p.goals ?? 0,
      rating: p.avgRating ? p.avgRating.toLocaleString(lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 }) : '',
      mins: p.minutes.map((m) => ({ day: m.day, min: m.minutes })),
      out: p.injury ? { from: tl.today, to: Math.min(last, p.backDay ?? last) } : null,
      note,
      tone,
    };
  });

  // Échéances : les retours de blessure à leur jour, les contrats qui finissent (souvent au-delà de la fenêtre).
  const deadlines: InGameTime['lanes'][number]['items'] = [];
  for (const p of tl.players) if (p.backDay != null && p.backDay <= last) deadlines.push({ day: p.backDay, text: t('ingameToday.time.returns', { name: p.name }), tone: 'good' });
  const all = snapshot.players as unknown as Record<string, unknown>[];
  const ending = new Map<string, string[]>();
  for (const p of all) {
    const end = typeof p.contractEnd === 'string' ? p.contractEnd.slice(0, 10) : '';
    if (!end || end > soon || typeof p.name !== 'string') continue;
    ending.set(end, [...(ending.get(end) ?? []), p.name.split(' ').at(-1)!]);
  }
  const firstEnd = [...ending.keys()].sort()[0];
  if (firstEnd) {
    const names = ending.get(firstEnd)!;
    const shown = names.slice(0, 4).join(', ') + (names.length > 4 ? '…' : '');
    const day = dayOf(firstEnd);
    deadlines.push({
      day: Math.min(last, Math.max(tl.today, day)),
      text: t('ingameToday.time.contracts', { count: names.length, date: short.format(new Date(`${firstEnd}T00:00:00Z`)), names: shown }),
      tone: 'warn',
      right: day >= last - 8,
    });
  }

  // Argent : ce que le jeu affiche aujourd'hui, et sa projection de fin de saison tout à droite.
  const info = ((snapshot as { clubInfo?: unknown }).clubInfo ?? {}) as Record<string, unknown>;
  const wagesLeft = typeof info.remainingWageBudget === 'string' ? info.remainingWageBudget.replace(/\s+/g, ' ').trim() : '';
  const symbol = wagesLeft.match(/[€$£]/)?.[0] ?? '';
  const amount = (v: number) => `${new Intl.NumberFormat(lang, { notation: 'compact', maximumFractionDigits: 1 }).format(v)}${symbol ? ` ${symbol}` : ''}`;
  const money: InGameTime['lanes'][number]['items'] = [];
  const now = [
    typeof info.transferBudget === 'number' ? t('ingameToday.time.money.transfers', { v: amount(info.transferBudget) }) : '',
    wagesLeft ? t('ingameToday.time.money.wages', { v: wagesLeft }) : '',
  ].filter(Boolean);
  if (now.length) money.push({ day: tl.today, text: now.join(' · '), tone: 'info' });
  const projection = ((info.projectionBalance as Record<string, unknown> | undefined)?.ProjectionEndOfSeasonOne as Record<string, unknown> | undefined)?.PropertyValue;
  if (typeof projection === 'number') money.push({ day: last, text: t('ingameToday.time.money.projection', { v: amount(projection) }), tone: projection < 0 ? 'bad' : 'good', right: true });

  const standing: InGameTime['lanes'][number]['items'] = [];
  const pos = leaguePosition(snapshot);
  const board = input.issues[0]?.board ?? '';
  const rank = pos ? t('ingameToday.time.standing', { rank: pos === 1 ? t('bigmatch.rank1') : t('bigmatch.rank', { n: pos }) }) : '';
  const line = [rank, board ? t('ingameToday.time.goal', { goal: board }) : ''].filter(Boolean).join(' · ');
  if (line) standing.push({ day: tl.today, text: line, tone: 'good' });

  const gazette: InGameTime['lanes'][number]['items'] = [];
  for (const g of input.issues) {
    const day = dayOf(g.weekEnd);
    if (day < 0 || day > last) continue;
    gazette.push({ day, text: t('ingameToday.time.issue', { n: g.number }), tone: 'info' });
  }

  const next = tl.matches.find((m) => !m.past);
  const todayDate = fmt({ dateStyle: 'full' }).format(iso(tl.start, tl.today));
  return {
    club: input.club,
    date: next?.day === tl.today ? `${todayDate} · ${t('ingameToday.time.matchDay')}` : todayDate,
    days: tl.days,
    today: tl.today,
    dayLabels,
    months,
    weekend,
    matches,
    players,
    lanes: [
      { label: t('ingameToday.time.lanes.deadlines'), items: deadlines },
      { label: t('ingameToday.time.lanes.money'), items: money },
      { label: t('ingameToday.time.lanes.standing'), items: standing },
      { label: t('ingameToday.time.lanes.gazette'), items: gazette },
    ],
    ui: {
      zooms: ['match', 'day', 'weeks', 'season', 'career'].map((z) => t(`ingameToday.time.zooms.${z}`)),
      zoomSoon: t('ingameToday.time.zoomSoon'),
      past: t('ingameToday.time.past'),
      future: t('ingameToday.time.future'),
      matches: t('ingameToday.time.lanes.matches'),
      moment: t('ingameToday.time.dock.moment'),
      xi: t('ingameToday.time.dock.xi'),
      decide: t('ingameToday.time.dock.decide'),
      around: t('ingameToday.time.dock.around'),
      noMatch: t('ingameToday.time.dock.noMatch'),
      noXi: t('ingameToday.time.dock.noXi'),
      cols: ['pos', 'player', 'form', 'sharp', 'apps', 'goals', 'rating'].map((c) => t(`ingameToday.time.dock.cols.${c}`)),
      go: {
        title: t('ingameToday.time.go.title'),
        squad: t('ingameToday.time.go.squad'),
        tactics: t('ingameToday.time.go.tactics'),
        recruitment: t('ingameToday.time.go.recruitment'),
        club: t('ingameToday.time.go.club'),
        back: t('ingameToday.time.go.back'),
        original: t('ingameToday.time.go.original'),
        failed: t('ingameToday.time.go.failed'),
      },
      readOnly: t('ingameToday.time.readOnly'),
    },
  };
}
