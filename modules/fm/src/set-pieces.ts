import type { FmPlayer } from "./player";
import { footInfo } from "./tactic";
import { takerScore } from "./takers";

/**
 * Coups de pied arrêtés (26/12/2026) : tireurs, joueurs de chaque groupe de FM27 et combinaisons conseillées, tirés du
 * onze de la tactique du moment.
 *
 * FM27 range les joueurs en huit groupes ordonnés (écran Coups de pied arrêtés, onglet Joueurs) ; chaque combinaison
 * pioche dans ces groupes pour donner les tâches (attaquer le premier poteau, rester derrière, marquer…). On classe ici
 * chaque joueur du onze dans chaque groupe d'après ses attributs, sur 20. Les combinaisons conseillées sont un point
 * de départ lisible : le tournoi du Labo de tactiques (vrai moteur du jeu) dira laquelle marque le plus.
 */
export type SpGroup =
  | "aerialThreats"
  | "boxThreats"
  | "creators"
  | "counterAttackers"
  | "aerialDefenders"
  | "trackers"
  | "blockers"
  | "recoveryDefenders";
export const SP_GROUPS: SpGroup[] = [
  "aerialThreats",
  "boxThreats",
  "creators",
  "counterAttackers",
  "aerialDefenders",
  "trackers",
  "blockers",
  "recoveryDefenders",
];
/** Groupes utilisés quand on attaque, puis quand on défend (même ordre que l'écran du jeu). */
export const SP_ATTACK_GROUPS: SpGroup[] = [
  "aerialThreats",
  "boxThreats",
  "creators",
  "recoveryDefenders",
];
export const SP_DEFENCE_GROUPS: SpGroup[] = [
  "aerialDefenders",
  "trackers",
  "blockers",
  "counterAttackers",
];

/** Places de chaque groupe, servies dans cet ordre (dix joueurs de champ en attaque, dix en défense). */
const SP_ATTACK_QUOTA: [SpGroup, number][] = [
  ["aerialThreats", 3],
  ["boxThreats", 2],
  ["creators", 2],
  ["recoveryDefenders", 3],
];
const SP_DEFENCE_QUOTA: [SpGroup, number][] = [
  ["aerialDefenders", 4],
  ["counterAttackers", 1],
  ["trackers", 3],
  ["blockers", 2],
];

/** Attributs utiles à chaque groupe, avec leur poids (le premier compte le plus). */
const GROUP_WEIGHTS: Record<SpGroup, [string, number][]> = {
  aerialThreats: [
    ["Heading", 3],
    ["JumpingReach", 3],
    ["Strength", 1.5],
    ["Bravery", 1],
    ["Movement", 1],
  ],
  boxThreats: [
    ["Finishing", 3],
    ["Movement", 2],
    ["Anticipation", 2],
    ["Composure", 1],
    ["Heading", 1],
  ],
  creators: [
    ["Passing", 3],
    ["Vision", 2],
    ["Technique", 2],
    ["Decisions", 1],
    ["Crossing", 1],
  ],
  counterAttackers: [
    ["Pace", 3],
    ["Acceleration", 3],
    ["Dribbling", 1],
    ["Finishing", 1],
    ["Anticipation", 0.5],
  ],
  aerialDefenders: [
    ["Heading", 3],
    ["JumpingReach", 3],
    ["Marking", 1.5],
    ["Positioning", 1],
    ["Strength", 1],
  ],
  trackers: [
    ["Marking", 3],
    ["Positioning", 2],
    ["Concentration", 2],
    ["Strength", 1],
    ["Anticipation", 1],
  ],
  blockers: [
    ["Strength", 3],
    ["Bravery", 2],
    ["Balance", 1],
    ["Aggression", 1],
    ["Positioning", 1],
  ],
  recoveryDefenders: [
    ["Pace", 2],
    ["Acceleration", 2],
    ["Positioning", 2],
    ["Tackling", 1.5],
    ["Anticipation", 1],
  ],
};

/** Seuil d'un joueur « fort » dans un groupe ou à une tâche, sur 20. */
export const SP_STRONG = 14;

const isKeeper = (p: FmPlayer) =>
  p.positions.length > 0 && p.positions.every((x) => x === "GB");

function weighted(p: FmPlayer, w: [string, number][]): number | null {
  let sum = 0;
  let tot = 0;
  for (const [k, x] of w) {
    const v = p.attributes[k];
    if (typeof v !== "number") continue;
    sum += v * x;
    tot += x;
  }
  // Sans l'attribut principal du groupe, pas de note.
  return tot && typeof p.attributes[w[0]![0]] === "number" ? sum / tot : null;
}

export function groupScore(p: FmPlayer, g: SpGroup): number | null {
  return isKeeper(p) ? null : weighted(p, GROUP_WEIGHTS[g]);
}

export interface SpRanked {
  player: FmPlayer;
  score: number;
}

function rank(
  pool: FmPlayer[],
  score: (p: FmPlayer) => number | null,
  n: number,
): SpRanked[] {
  return pool
    .map((player) => ({ player, score: score(player) }))
    .filter((x): x is SpRanked => x.score != null)
    .sort((a, b) => b.score - a.score)
    .slice(0, n);
}

/**
 * Corner tiré d'un côté avec un effet : un droitier tire rentrant depuis la gauche et sortant depuis la droite. Le
 * mauvais pied coûte 2 points (4 s'il ne joue que de l'autre pied), un pied inconnu 0,5.
 */
export type CornerSide = "left" | "right";
export type Swing = "in" | "out";
export function cornerScore(
  p: FmPlayer,
  side: CornerSide,
  swing: Swing,
): number | null {
  const base = takerScore(p, "corners");
  if (base == null || isKeeper(p)) return null;
  const fi = footInfo(p);
  // Pied qui donne l'effet voulu : rentrant = pied opposé au côté du corner.
  const want = (side === "left") === (swing === "in") ? "R" : "L";
  if (fi.strong === "B" || fi.strong === want) return base;
  if (!fi.strong) return base - 0.5;
  return base - (fi.only ? 4 : 2);
}

export type SpTaskKey =
  | "penalties"
  | "directFreeKicks"
  | "wideFreeKicks"
  | "longThrows"
  | "cornerLeftIn"
  | "cornerLeftOut"
  | "cornerRightIn"
  | "cornerRightOut";
export const SP_TASKS: SpTaskKey[] = [
  "penalties",
  "directFreeKicks",
  "wideFreeKicks",
  "cornerLeftIn",
  "cornerLeftOut",
  "cornerRightIn",
  "cornerRightOut",
  "longThrows",
];

function taskScore(p: FmPlayer, k: SpTaskKey): number | null {
  if (isKeeper(p)) return null;
  switch (k) {
    case "penalties":
      return takerScore(p, "penalties");
    case "directFreeKicks":
      return takerScore(p, "freeKicks");
    case "wideFreeKicks":
      return weighted(p, [
        ["Crossing", 3],
        ["FreeKicks", 2],
        ["Technique", 1],
      ]);
    case "longThrows":
      return takerScore(p, "longThrows");
    case "cornerLeftIn":
      return cornerScore(p, "left", "in");
    case "cornerLeftOut":
      return cornerScore(p, "left", "out");
    case "cornerRightIn":
      return cornerScore(p, "right", "in");
    case "cornerRightOut":
      return cornerScore(p, "right", "out");
  }
}

/** Conseil lisible : clé de traduction (fm.sp.advice.<area>.<key>) et ses valeurs. */
export type SpArea =
  "attCorner" | "defCorner" | "directFk" | "wideFk" | "throwIn" | "team";
export interface SpAdvice {
  area: SpArea;
  key: string;
  params?: Record<string, string | number>;
}

export interface SetPiecePlan {
  takers: Record<SpTaskKey, SpRanked[]>;
  groups: Record<SpGroup, SpRanked[]>;
  /** Corners : effet conseillé de chaque côté (celui du meilleur tireur disponible). */
  corners: Record<CornerSide, { swing: Swing; taker: SpRanked } | null>;
  advice: SpAdvice[];
}

/** Plan complet à partir du onze (gardien compris : il est simplement écarté des tâches). */
export function setPiecePlan(xi: FmPlayer[]): SetPiecePlan {
  const field = xi.filter((p) => !isKeeper(p));
  const takers = Object.fromEntries(
    SP_TASKS.map((k) => [k, rank(field, (p) => taskScore(p, k), 2)]),
  ) as Record<SpTaskKey, SpRanked[]>;
  // Chaque joueur de champ va dans un seul groupe en attaque et un seul en défense (dix joueurs pour dix places), en
  // servant d'abord les groupes qui comptent le plus : sinon les centraux, bons de la tête, se retrouvaient aussi
  // « défenseurs de repli ».
  const groups = {} as Record<SpGroup, SpRanked[]>;
  for (const quota of [SP_ATTACK_QUOTA, SP_DEFENCE_QUOTA]) {
    const used = new Set<string>();
    for (const [g, n] of quota) {
      groups[g] = rank(
        field.filter((p) => !used.has(p.id)),
        (p) => groupScore(p, g),
        n,
      );
      for (const r of groups[g]) used.add(r.player.id);
    }
  }

  const pickCorner = (side: CornerSide) => {
    const i = takers[side === "left" ? "cornerLeftIn" : "cornerRightIn"][0];
    const o = takers[side === "left" ? "cornerLeftOut" : "cornerRightOut"][0];
    if (!i && !o) return null;
    // À égalité (à un demi-point près), le rentrant : il file vers le but et gêne le gardien.
    if (i && (!o || i.score >= o.score - 0.5))
      return { swing: "in" as const, taker: i };
    return { swing: "out" as const, taker: o! };
  };
  const corners = { left: pickCorner("left"), right: pickCorner("right") };

  const advice: SpAdvice[] = [];
  const cornerTakers = new Set([
    corners.left?.taker.player.id,
    corners.right?.taker.player.id,
  ]);
  // Joueurs forts de la tête, hors tireurs de corner (ils ne peuvent pas tirer et reprendre).
  const aerial = rank(
    field.filter((p) => !cornerTakers.has(p.id)),
    (p) => groupScore(p, "aerialThreats"),
    11,
  ).filter((r) => r.score >= SP_STRONG);
  const best = aerial[0]?.player.name ?? "";
  if (aerial.length >= 3) {
    advice.push({
      area: "attCorner",
      key: "manyHeaders",
      params: {
        n: aerial.length,
        names: aerial
          .slice(0, 3)
          .map((r) => r.player.name)
          .join(", "),
      },
    });
    advice.push({
      area: "team",
      key: "playForSetPieces",
      params: { n: aerial.length },
    });
  } else if (aerial.length >= 1) {
    advice.push({
      area: "attCorner",
      key: "fewHeaders",
      params: { name: best },
    });
  } else {
    advice.push({ area: "attCorner", key: "noHeaders" });
  }
  const rec = groups.recoveryDefenders.slice(0, 2).map((r) => r.player.name);
  if (rec.length)
    advice.push({
      area: "attCorner",
      key: "stayBack",
      params: { names: rec.join(", ") },
    });

  const defenders = rank(
    field,
    (p) => groupScore(p, "aerialDefenders"),
    11,
  ).filter((r) => r.score >= SP_STRONG);
  if (defenders.length >= 4)
    advice.push({
      area: "defCorner",
      key: "zonal",
      params: { n: defenders.length },
    });
  else if (defenders.length >= 2)
    advice.push({
      area: "defCorner",
      key: "mixed",
      params: { names: defenders.map((r) => r.player.name).join(", ") },
    });
  else advice.push({ area: "defCorner", key: "manMark" });
  const runner = groups.counterAttackers[0];
  if (runner && runner.score >= SP_STRONG + 1)
    advice.push({
      area: "defCorner",
      key: "leaveForward",
      params: { name: runner.player.name },
    });

  const fk = takers.directFreeKicks[0];
  if (fk && fk.score >= SP_STRONG + 1)
    advice.push({
      area: "directFk",
      key: "shoot",
      params: { name: fk.player.name },
    });
  else if (fk && fk.score >= 12)
    advice.push({
      area: "directFk",
      key: "mix",
      params: { name: fk.player.name },
    });
  else advice.push({ area: "directFk", key: "cross" });

  const wide = takers.wideFreeKicks[0];
  if (wide && aerial.length)
    advice.push({
      area: "wideFk",
      key: "toHeader",
      params: { taker: wide.player.name, name: best },
    });
  else if (wide)
    advice.push({
      area: "wideFk",
      key: "low",
      params: { taker: wide.player.name },
    });

  const thrower = takers.longThrows[0];
  if (thrower && (thrower.player.attributes.LongThrows ?? 0) >= 15)
    advice.push({
      area: "throwIn",
      key: "long",
      params: { name: thrower.player.name },
    });
  else advice.push({ area: "throwIn", key: "short" });

  return { takers, groups, corners, advice };
}
