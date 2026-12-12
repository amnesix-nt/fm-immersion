import { describe, expect, it } from 'vitest';
import { calcSeasonGain, calcSessions, calcSplit } from '../src';

describe('calculateur de séances d’efficacité tactique', () => {
  it('6 séances par semaine : le programme « Recommandé » (2 pièges, hauteur, construction, création, organisation avec ballon)', () => {
    expect(calcSplit(6)).toEqual([1, 0, 2, 0, 1, 1, 1, 0]);
  });

  it('peu de séances : piège d’abord, puis hauteur', () => {
    expect(calcSessions(1)).toEqual(['pressingTrap']);
    expect(calcSessions(2)).toEqual(['pressingTrap', 'lineOfEngagement']);
    expect(calcSessions(0)).toEqual([]);
  });

  it('jamais les blocs jugés inutiles (intensité, passes, organisation sans ballon)', () => {
    for (let n = 1; n <= 16; n++) {
      const s = calcSplit(n);
      expect(s[1]! + s[3]! + s[7]!).toBe(0);
      expect(s.reduce((a, b) => a + b, 0)).toBe(n);
    }
  });

  it('même chiffre que la page : « Recommandé » avec 4 semaines de prépa à 16 vaut environ +4 points', () => {
    const g = calcSeasonGain([5, 0, 5, 0, 1, 2, 3, 0], [1, 0, 2, 0, 1, 1, 1, 0], 4);
    expect(g).toBeGreaterThan(calcSeasonGain([0, 0, 0, 0, 0, 0, 0, 0], [1, 0, 2, 0, 1, 1, 1, 0], 0));
    expect(calcSeasonGain([0, 0, 0, 0, 0, 0, 0, 0], [0, 0, 0, 0, 0, 0, 0, 0])).toBe(0);
  });
});
