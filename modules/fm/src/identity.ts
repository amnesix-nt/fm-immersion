import { gameText } from './project';
import type { FmSnapshot } from './snapshot';

/**
 * Identité du club : les lignes de la « culture du club » voulue par la direction (bloc `custom.club.cultureBoard` de
 * l'instantané, texte du jeu dans la langue du joueur), et ce qu'une recrue possible en respecte.
 *
 * Le texte du jeu n'est pas traduit ni interprété au-delà de deux règles sûres :
 * - une limite d'âge (« moins de 23 ans », « under 23 ») : respectée si le joueur est plus jeune ;
 * - une nationalité : la ligne contient un mot qui commence par une nationalité connue de la partie (« allemands »
 *   pour « allemand ») : respectée si c'est celle du joueur.
 * Les autres lignes (pays où joue le joueur, formation des jeunes…) sont montrées telles quelles, sans jugement.
 */
export interface IdentityRule {
  text: string;
  /** true : respectée ; false : non ; null : on ne sait pas juger cette ligne. */
  ok: boolean | null;
  /** Règle reconnue : `age` (limite d'âge), `nationality`, ou `other` (non jugée). */
  kind: 'age' | 'nationality' | 'other';
}

/** Les lignes de la culture du club, nettoyées des balises du jeu. */
export function clubIdentity(snap: FmSnapshot): string[] {
  const raw = ((snap as { custom?: { club?: { cultureBoard?: unknown } } }).custom?.club?.cultureBoard ?? '') as unknown;
  if (typeof raw !== 'string') return [];
  return raw
    .split(/\r?\n/)
    .map(gameText)
    .filter((s) => s.length > 3)
    .slice(0, 8);
}

const AGE = /(?:moins de|under|unter|menores de|sotto i)\s*(\d{2})/i;
const words = (s: string) => s.toLowerCase().split(/[^\p{L}-]+/u).filter(Boolean);

/**
 * `known` : les nationalités vues dans la partie (effectif et cibles), telles que le jeu les écrit, pour reconnaître
 * une ligne qui parle de nationalité.
 */
export function identityCheck(lines: string[], p: { age?: number | null; nationality?: string | null }, known: readonly string[] = []): IdentityRule[] {
  const nats = [...new Set(known.map((n) => n.toLowerCase().trim()).filter((n) => n.length >= 4))];
  const mine = p.nationality?.toLowerCase().trim() ?? '';
  return lines.map((text) => {
    const age = AGE.exec(text);
    if (age) return { text, ok: typeof p.age === 'number' ? p.age < Number(age[1]) : null, kind: 'age' as const };
    const ws = words(text);
    const hit = nats.filter((n) => ws.some((w) => w.startsWith(n)));
    if (hit.length) return { text, ok: mine ? hit.includes(mine) : null, kind: 'nationality' as const };
    return { text, ok: null, kind: 'other' as const };
  });
}
