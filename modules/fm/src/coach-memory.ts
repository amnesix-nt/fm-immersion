import type { FmPlayer } from './player';

/**
 * Mémoire du « pourquoi » (cahier de conception du skin « La Marge », 19/12/2026) : ce que l'adjoint a conseillé, ce que
 * le coach a décidé, à quelle date du jeu et avec quels chiffres. Plus tard, l'adjoint y revient : il maintient son
 * avis, ou reconnaît qu'il s'était trompé. Tout est calculé, rien n'est inventé : les matchs joués depuis et la note
 * moyenne viennent des instantanés du jeu.
 *
 * Première sorte de décision retenue : le changement de titulaire proposé avant un match (« Je change » / « Je garde »).
 */
export type MemoryKind = 'starter';
/** `followed` : le coach a suivi le conseil ; `kept` : il a gardé son choix. */
export type MemoryChoice = 'followed' | 'kept';
/** Issue d'une décision revue : l'adjoint maintient, reconnaît son erreur, ou constate que son conseil a payé. */
export type MemoryOutcome = 'maintain' | 'coachRight' | 'paidOff' | 'adjointWrong';

/** Les chiffres du moment de la décision. */
export interface StarterMemoryContext {
  pos: string;
  starterId: string;
  starterName: string;
  betterId: string;
  betterName: string;
  starterFit: number;
  betterFit: number;
  /** Matchs joués à la date de la décision (pour compter ceux joués depuis). */
  starterApps: number | null;
  betterApps: number | null;
}

export interface CoachMemory {
  key: string;
  kind: MemoryKind;
  choice: MemoryChoice;
  /** Date du jeu de la décision (AAAA-MM-JJ). */
  gameDate: string;
  context: StarterMemoryContext;
  /** Date du jeu à laquelle l'adjoint est revenu dessus, et ce qu'il a conclu. */
  reviewedAt: string | null;
  outcome: MemoryOutcome | null;
}

/** Ce que l'adjoint a à dire sur une ancienne décision, prêt à être mis en phrase. */
export interface MemoryFollowUp {
  key: string;
  outcome: MemoryOutcome;
  tone: 'good' | 'warn';
  /** Date du jeu de la décision. */
  decidedOn: string;
  starter: string;
  better: string;
  /** Le joueur dont on parle (celui qui a joué) : matchs depuis la décision et note moyenne de la saison. */
  games: number;
  rating: number;
}

/** Une décision par poste, par paire de joueurs et par date du jeu. */
export const starterMemoryKey = (c: Pick<StarterMemoryContext, 'pos' | 'starterId' | 'betterId'>, gameDate: string) =>
  `starter|${c.pos}|${c.starterId}|${c.betterId}|${gameDate.slice(0, 10)}`;

const DAY = 86_400_000;
const daysBetween = (from: string, to: string) => Math.round((Date.parse(`${to.slice(0, 10)}T00:00:00Z`) - Date.parse(`${from.slice(0, 10)}T00:00:00Z`)) / DAY);

/** Avant de juger : au moins trois semaines de jeu et trois matchs joués par le joueur concerné. */
export const REVIEW_AFTER_DAYS = 21;
export const REVIEW_AFTER_GAMES = 3;
/** Une conclusion reste affichée dix jours de jeu, puis l'adjoint n'en parle plus. */
export const FOLLOW_UP_SHOWN_DAYS = 10;
const GOOD_RATING = 6.9;
const POOR_RATING = 6.6;

/**
 * Juge une décision à la date du jeu donnée. `null` : trop tôt, joueur parti, ou rien de net à dire.
 * - Le coach a gardé son titulaire : bien noté, l'adjoint reconnaît son erreur ; mal noté, il maintient son avis.
 * - Le coach a suivi le conseil : le remplaçant lancé est bien noté, le conseil a payé ; mal noté, l'adjoint le dit.
 */
export function judgeMemory(m: CoachMemory, players: FmPlayer[], gameDate: string): MemoryFollowUp | null {
  if (m.kind !== 'starter' || daysBetween(m.gameDate, gameDate) < REVIEW_AFTER_DAYS) return null;
  const c = m.context;
  const kept = m.choice === 'kept';
  const p = players.find((x) => x.id === (kept ? c.starterId : c.betterId));
  const before = kept ? c.starterApps : c.betterApps;
  if (!p || p.apps == null || before == null || p.avgRating == null) return null;
  const games = p.apps - before;
  if (games < REVIEW_AFTER_GAMES) return null;
  const good = p.avgRating >= GOOD_RATING;
  const poor = p.avgRating < POOR_RATING;
  if (!good && !poor) return null;
  const outcome: MemoryOutcome = kept ? (good ? 'coachRight' : 'maintain') : good ? 'paidOff' : 'adjointWrong';
  return { key: m.key, outcome, tone: good ? 'good' : 'warn', decidedOn: m.gameDate.slice(0, 10), starter: c.starterName, better: c.betterName, games, rating: p.avgRating };
}

/**
 * Ce que l'adjoint dit aujourd'hui de tes anciennes décisions. `toMark` : les décisions qu'il vient de juger, à
 * enregistrer avec leur date et leur issue (une conclusion n'est tirée qu'une fois). Les conclusions déjà tirées
 * restent affichées quelques jours, avec les chiffres du jour.
 */
export function memoryFollowUps(memories: CoachMemory[], players: FmPlayer[], gameDate: string): { shown: MemoryFollowUp[]; toMark: { key: string; outcome: MemoryOutcome }[] } {
  const shown: MemoryFollowUp[] = [];
  const toMark: { key: string; outcome: MemoryOutcome }[] = [];
  for (const m of memories) {
    if (m.reviewedAt && m.outcome) {
      const since = daysBetween(m.reviewedAt, gameDate);
      if (since < 0 || since > FOLLOW_UP_SHOWN_DAYS) continue;
      const again = judgeMemory(m, players, gameDate);
      if (again) shown.push({ ...again, outcome: m.outcome, tone: m.outcome === 'coachRight' || m.outcome === 'paidOff' ? 'good' : 'warn' });
      continue;
    }
    const f = judgeMemory(m, players, gameDate);
    if (!f) continue;
    shown.push(f);
    toMark.push({ key: m.key, outcome: f.outcome });
  }
  return { shown: shown.slice(0, 3), toMark };
}
