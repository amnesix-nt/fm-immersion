import type { SessionId, TrainingWeek } from './training';

/**
 * Codes des séances dans un programme d'entraînement exporté par FM27 (fichier .fmf du dossier `schedules`),
 * relevés le 17/11/2026 sur FM27 27.1 : un export du jeu, ses modèles et des fichiers chargés en jeu.
 * - compréhension tactique 0 à 7, dans l'ordre du jeu ;
 * - préparation de match 100 à 108 (le jeu les retire d'une semaine sans match) ;
 * - développement 200 à 203 : les variantes « Attaque - … », « Théorie - … », « Technique - … », « Transition - … »
 *   n'ont pas de code dans FM27 (204 et plus s'affichent vides) : elles prennent le travail avec ballon le plus proche ;
 * - physique 300 (repos) à 304, esprit d'équipe 400, programme de proximité 401, match 500.
 */
export const FM27_SESSION_CODE: Record<SessionId, number> = {
  passingStyle: 0,
  buildUpStrategy: 1,
  chanceCreation: 2,
  inPossessionShape: 3,
  lineOfEngagement: 4,
  pressingIntensity: 5,
  pressingTrap: 6,
  outOfPossessionShape: 7,
  pressAvoidance: 100,
  ballProgression: 101,
  finalThird: 102,
  defensiveBlock: 103,
  defensivePositioning: 104,
  defensiveEngagement: 105,
  corners: 106,
  freeKicks: 107,
  setPiecesPenalties: 108,
  individualDevelopment: 200,
  attackingBalanced: 201,
  attackingPatient: 201,
  attackingDirect: 201,
  attackingWings: 201,
  theoryAttacking: 201,
  techChanceCreation: 201,
  techChanceConversion: 201,
  transitionProgress: 201,
  defendingBalanced: 202,
  defendingEngaged: 202,
  defendingDisengaged: 202,
  defendingWide: 202,
  theoryDefensive: 202,
  techGroundDefense: 202,
  techAerialDefense: 202,
  transitionRestrict: 202,
  transitionPress: 202,
  possessionBallWork: 203,
  techBallRetention: 203,
  setPiecesDelivery: 106,
  rest: 300,
  recovery: 301,
  lightConditioning: 302,
  conditioning: 303,
  heavyConditioning: 304,
  teamBonding: 400,
  communityOutreach: 401,
  travel: 300,
  match: 500,
};

export const FM27_REST = 300;

/** Les 7 jours × 3 créneaux d'un programme FM27, dans l'ordre de la semaine de l'appli (séance 1, séance 2, extra). */
export function fm27ScheduleDays(week: Pick<TrainingWeek, 'days'>): number[][] {
  const out: number[][] = [];
  for (let wd = 0; wd < 7; wd++) {
    const d = week.days.find((x) => x.weekday === wd);
    if (!d || d.kind === 'off') {
      out.push([FM27_REST, FM27_REST, FM27_REST]);
      continue;
    }
    // Jour de match : le match au milieu, comme dans les programmes du jeu ; FM27 le place lui-même d'après le calendrier.
    if (d.kind === 'match') {
      out.push([FM27_REST, FM27_SESSION_CODE.match, FM27_REST]);
      continue;
    }
    out.push(d.sessions.map((s) => (s ? FM27_SESSION_CODE[s] : FM27_REST)));
  }
  return out;
}

/** Nom du programme dans la liste du jeu : « FM Immersion - 27.09 » (lundi de la semaine ; pas de « / », interdit dans un nom de fichier, que l'appli retirerait du fichier mais pas de la demande au plugin). */
export function fm27ScheduleName(monday: string): string {
  return `FM Immersion - ${monday.slice(8, 10)}.${monday.slice(5, 7)}`;
}

/**
 * Demande au plugin FM27 (0.7.0) de poser la semaine dans le jeu : import du programme déjà écrit dans `schedules`,
 * puis assignation au lundi donné dans le calendrier de l'équipe première. Déposée dans le dossier du plugin
 * (`fmimmersion-entrainement.json`) sur clic du joueur ; la clé change à chaque clic pour que le plugin la refasse.
 */
export function fm27TrainingRequest(monday: string, clickedAt: string, schedule = fm27ScheduleName(monday)): string {
  return JSON.stringify({ format: 'fmi-entrainement/1', key: `${monday}|${schedule}|${clickedAt}`, schedule, monday }, null, 1);
}

export type Fm27TrainingStatus = 'pending' | 'ok' | 'error';

/** Compte rendu du plugin (`fmimmersion-entrainement-reponse.json`). */
export interface Fm27TrainingAnswer {
  key: string;
  status: Fm27TrainingStatus;
  step: string;
  message: string;
  /** Semaine en cours lue dans le jeu avant et après (jour puis trois séances, 28 textes), si c'est la semaine en cours. */
  weekBefore: string[] | null;
  weekAfter: string[] | null;
  plugin: string | null;
}

/** Lit le compte rendu du plugin ; null s'il est illisible ou s'il répond à une autre demande. */
export function parseFm27TrainingAnswer(raw: string, key: string): Fm27TrainingAnswer | null {
  try {
    const o = JSON.parse(raw) as Record<string, unknown>;
    if (o.format !== 'fmi-entrainement-reponse/1' || o.key !== key) return null;
    const status = o.status;
    if (status !== 'pending' && status !== 'ok' && status !== 'error') return null;
    const week = (v: unknown) => (Array.isArray(v) && v.length === 28 && v.every((x) => typeof x === 'string') ? (v as string[]) : null);
    return {
      key,
      status,
      step: typeof o.step === 'string' ? o.step : '',
      message: typeof o.message === 'string' ? o.message : '',
      weekBefore: week(o.weekBefore),
      weekAfter: week(o.weekAfter),
      plugin: typeof o.plugin === 'string' ? o.plugin : null,
    };
  } catch {
    return null;
  }
}

/** Semaine déjà posée dans FM27 pour un lundi : ses séances (codes FM27) et le nom du programme importé. */
export interface Fm27PlacedWeek {
  days: string;
  name: string;
}

/**
 * Nom du programme à poser pour un lundi. Le jeu garde un programme importé sous son nom : si la semaine a changé
 * depuis la dernière pose (match ajouté, style changé), il faut un autre nom, sinon le jeu réassignerait l'ancien
 * contenu. « FM Immersion - 15.02 », puis « FM Immersion - 15.02 (2) », « (3) »…
 */
export function fm27PlacementName(monday: string, days: number[][], placed?: Fm27PlacedWeek): string {
  const base = fm27ScheduleName(monday);
  if (!placed || placed.days === JSON.stringify(days)) return placed?.name ?? base;
  const n = Number(/\((\d+)\)$/.exec(placed.name)?.[1] ?? 1);
  return `${base} (${n + 1})`;
}

/** Semaines à poser (dans l'ordre) : celles jamais posées ou dont les séances ont changé. */
export function fm27WeeksToPlace(
  weeks: { monday: string; days: number[][] }[],
  placed: Record<string, Fm27PlacedWeek>,
): { monday: string; days: number[][]; name: string }[] {
  return weeks
    .filter((w) => placed[w.monday]?.days !== JSON.stringify(w.days))
    .map((w) => ({ ...w, name: fm27PlacementName(w.monday, w.days, placed[w.monday]) }));
}
