import type { EffArea } from './project';

/**
 * Calculateur de séances d'efficacité tactique (fichier « calculateur_seances_efficacite_tactique.html » envoyé par
 * le joueur le 12/12/2026, tiré de ses tests). Le modèle est repris tel quel :
 * - une séance ajoute 6 points (sur 100) au niveau de son bloc ;
 * - elle garde 100 % la première semaine, puis environ 75, 58, 50 %… (POIDS), 25 % au-delà de 16 semaines ;
 * - gain en points sur la saison d'un bloc au niveau 100 (moyenne sur 5 tactiques) : piège 1,9, hauteur 1,2,
 *   organisation avec ballon 0,8, création 0,5, passes 0,3, construction 0,2, intensité 0,2, organisation sans
 *   ballon 0 ; les premiers niveaux comptent plus (racine carrée du niveau) ;
 * - la répartition ne se fait que sur cinq blocs : hauteur, piège, construction, création, organisation avec ballon.
 * La répartition reprend celle du calculateur : ajout séance par séance du meilleur bloc, puis échanges tant que la
 * moyenne de la saison monte. Résultat pour 6 séances par semaine en saison : piège 2, et une séance de hauteur,
 * construction, création et organisation avec ballon, le « Recommandé » du calculateur.
 */

/** Les huit blocs du calculateur, dans son ordre, avec la séance FM27 correspondante. */
export const CALC_BLOCKS: EffArea[] = ['lineOfEngagement', 'pressingIntensity', 'pressingTrap', 'passingStyle', 'buildUpStrategy', 'chanceCreation', 'inPossessionShape', 'outOfPossessionShape'];
/** Gain (points sur la saison) d'un bloc au niveau 100. */
export const CALC_VALUE = [1.2, 0.2, 1.9, 0.3, 0.2, 0.5, 0.8, 0];
/** Blocs entre lesquels le calculateur répartit : hauteur, piège, construction, création, organisation avec ballon. */
const CALC_PICKS = [0, 2, 4, 5, 6];
const UNIT = 6;
const WEIGHTS = [1, 0.75, 0.5833, 0.5, 0.5, 0.48, 0.45, 0.39, 0.3333, 0.326, 0.319, 0.31, 0.3, 0.28, 0.265, 0.255];
const TAIL = 0.25;
export const CALC_MAX_WEEK = 16;
export const CALC_MAX_BLOCK = 8;
/** Saison type du calculateur (38 matchs, une semaine par journée). */
const SEASON_WEEKS = 38;

/** Niveaux des huit blocs à la fin de la semaine `w` de la saison (prépa de `prepWeeks` semaines avant). */
export function calcLevels(prep: number[], season: number[], prepWeeks: number, w: number): number[] {
  const n = prepWeeks + w;
  return CALC_BLOCKS.map((_, z) => {
    let t = 0;
    for (let a = 0; a < n; a++) {
      const k = n - 1 - a;
      t += (k < prepWeeks ? prep : season)[z]! * UNIT * (a < WEIGHTS.length ? WEIGHTS[a]! : TAIL);
    }
    return Math.min(100, t);
  });
}

/** Points gagnés par rapport à aucun entraînement tactique, au rythme d'une semaine aux niveaux donnés. */
export const calcPace = (levels: number[]) => levels.reduce((t, x, z) => t + CALC_VALUE[z]! * Math.sqrt(x / 100), 0);

/** Gain moyen sur la saison d'un programme (séances par bloc et par semaine, en prépa et en saison). */
export function calcSeasonGain(prep: number[], season: number[], prepWeeks = 0, weeks = SEASON_WEEKS): number {
  let sum = 0;
  for (let w = 1; w <= weeks; w++) sum += calcPace(calcLevels(prep, season, prepWeeks, w));
  return sum / weeks;
}

/** Semaines de saison des programmes tout faits du calculateur, dans son ordre (le « Recommandé » d'abord). */
const CALC_SEASON_PRESETS: number[][] = [
  [1, 0, 2, 0, 1, 1, 1, 0],
  [2, 0, 2, 0, 0, 1, 1, 0],
  [2, 0, 2, 0, 0, 1, 2, 0],
  [1, 0, 1, 1, 1, 1, 1, 0],
  [2, 0, 2, 0, 1, 0, 1, 0],
  [0, 0, 6, 0, 0, 0, 0, 0],
];

const memo = new Map<number, number[]>();

/**
 * Meilleure répartition de `count` séances tactiques par semaine de saison (sans prépa), par bloc dans l'ordre de
 * CALC_BLOCKS. Même algorithme que le bouton « Répartir mes séances » du calculateur.
 */
export function calcSplit(count: number): number[] {
  const n = Math.max(0, Math.min(CALC_MAX_WEEK, Math.round(count)));
  const hit = memo.get(n);
  if (hit) return [...hit];
  const none = CALC_BLOCKS.map(() => 0);
  const s = [...none];
  const score = () => calcSeasonGain(none, s);
  for (let i = 0; i < n; i++) {
    let best = -1;
    let pick = CALC_PICKS.find((z) => s[z]! < CALC_MAX_BLOCK)!;
    for (const z of CALC_PICKS) {
      if (s[z]! >= CALC_MAX_BLOCK) continue;
      s[z]!++;
      const v = score();
      s[z]!--;
      if (v > best + 1e-9) {
        best = v;
        pick = z;
      }
    }
    s[pick]!++;
  }
  for (let round = 0; round < 30; round++) {
    let best = score() + 1e-6;
    let move: [number, number] | null = null;
    for (const i of CALC_PICKS)
      for (const j of CALC_PICKS) {
        if (i === j || !s[i] || s[j]! >= CALC_MAX_BLOCK) continue;
        s[i]!--;
        s[j]!++;
        const v = score();
        s[i]!++;
        s[j]!--;
        if (v > best) {
          best = v;
          move = [i, j];
        }
      }
    if (!move) break;
    s[move[0]]!--;
    s[move[1]]!++;
  }
  // Comme le calculateur : un programme tout fait du même total, à moins de 0,3 point du maximum, est préféré
  // (plus équilibré).
  const top = score();
  const preset = CALC_SEASON_PRESETS.find((p) => p.reduce((a, b) => a + b, 0) === n && top - calcSeasonGain(none, p) < 0.3);
  const out = preset ? [...preset] : s;
  memo.set(n, [...out]);
  return out;
}

/**
 * Les séances tactiques de la semaine selon le calculateur : `count` zones, les plus rentables d'abord (une de
 * chaque bloc retenu, par gain décroissant, puis les répétitions), pour que les premières places aillent au piège
 * et à la hauteur quand la semaine en laisse moins que prévu.
 */
export function calcSessions(count: number): EffArea[] {
  const split = calcSplit(count);
  const order = CALC_BLOCKS.map((_, z) => z).sort((a, b) => CALC_VALUE[b]! - CALC_VALUE[a]!);
  const out: EffArea[] = [];
  for (let round = 0; out.length < count && round < CALC_MAX_BLOCK; round++)
    for (const z of order) if (split[z]! > round && out.length < count) out.push(CALC_BLOCKS[z]!);
  return out;
}
