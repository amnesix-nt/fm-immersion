import { describe, expect, it } from 'vitest';
import { ceilingIsEst, DEFAULT_MONEY_RATE, targetOf, wellKnown } from '../src';

const base = { id: 7, name: 'Test', age: 20, positionsText: 'MC', attributes: { Passing: 12 } };

describe('précision Effectif et Mercato', () => {
  it('prend la vraie valeur lue dans la base avant la fourchette des recruteurs', () => {
    const t = targetOf({ ...base, valueRaw: 1_000_000, wageWeekly: 2_000, ca: 120, pa: 150, scout: { value: { min: 3e6, max: 5e6 } } })!;
    expect(t.value).toBe(Math.round(1_000_000 * DEFAULT_MONEY_RATE));
    expect(t.wage).toBeGreaterThan(2_000);
    expect(ceilingIsEst(t)).toBe(false);
    expect(wellKnown(t)).toBe(true);
  });

  it('met à part une cible mal connue des recruteurs', () => {
    const t = targetOf({ ...base, scout: { knowledge: 30 } })!;
    expect(ceilingIsEst(t)).toBe(true);
    expect(wellKnown({ ...t, scout: { ...t.scout!, knowledge: 30 } })).toBe(false);
    expect(wellKnown({ ...t, scout: { ...t.scout!, knowledge: 80 } })).toBe(true);
  });
});

describe('cibles à portée', () => {
  it('écarte une cible bien trop chère ou trop payée pour le club', async () => {
    const { clubReachFromSquad, targetReach } = await import('../src');
    const club = clubReachFromSquad([{ wage: 10_000 }, { wage: 20_000 }], { transferBudget: 1_000_000, wageRoom: 5_000 });
    const star = targetOf({ ...base, club: 'Grand Club', contractEnd: '2031-06-30', valueRaw: 50_000_000, wageWeekly: 200_000 })!;
    const cheap = targetOf({ ...base, club: 'Petit Club', contractEnd: '2031-06-30', valueRaw: 300_000, wageWeekly: 3_000 })!;
    expect(targetReach(star, club, '2027-01-01').level).toBe('out');
    expect(targetReach(cheap, club, '2027-01-01').level).not.toBe('out');
  });
});
