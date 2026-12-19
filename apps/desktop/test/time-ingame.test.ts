import { timelineOf, type FmSnapshot } from '@fm-immersion/module-fm';
import i18next from 'i18next';
import { readFileSync } from 'node:fs';
import { describe, expect, it } from 'vitest';
import en from '../src/i18n/en.json';
import fr from '../src/i18n/fr.json';
import { inGameTime } from '../src/lib/time-ingame';

const player = (id: number, name: string, over: Record<string, unknown> = {}) => ({ id, name, age: 24, positions: [], condition: 95, sharpness: 90, contractEnd: '2031-06-30', apps: 5, goals: 0, avgRating: 6.9, squadNumber: id, bestPosition: 'M (C)', ...over });
const snap = (gameDate: string, players: unknown[], extra: Record<string, unknown> = {}) =>
  ({ schema: 1, game: 'fm27', club: 'Hertha', gameDate, players, ...extra }) as unknown as FmSnapshot;

describe('« Le Temps » dans FM27', () => {
  const next = {
    opponent: 'Kickers', competition: '3. Liga', location: 'Domicile', inDays: "Aujourd'hui",
    next5Opponent0: 'Kickers', next5Opponent1: 'Wuppertal',
    next5: [{ DisplayValue: "Aujourd'hui" }, { DisplayValue: 'Dans 3 jours' }],
  };
  const today = snap('2029-10-10', [player(1, 'Ayoni Santos', { condition: 74 }), player(2, 'Sven Engels', { injury: 'Entorse', injuryReturnDays: 5 }), player(3, 'Marius Gersbeck', { sharpness: 41, contractEnd: '2030-06-30' })], {
    nextMatch: next,
    clubInfo: { transferBudget: 19_121_059, remainingWageBudget: '236K € p/m', projectionBalance: { ProjectionEndOfSeasonOne: { PropertyValue: -5_817_561 } } },
  });

  it('range les matchs à venir et les joueurs sur la ligne de jours', () => {
    const tl = timelineOf([{ gameDate: '2029-10-10', data: today }], { starters: ['3'] })!;
    expect(tl.days).toBe(35);
    expect(tl.today).toBe(10);
    expect(tl.matches.map((m) => [m.day, m.opponent, m.past])).toEqual([[10, 'Kickers', false], [13, 'Wuppertal', false]]);
    expect(tl.players[0]!.name).toBe('Marius Gersbeck');
    expect(tl.players.find((p) => p.id === '2')!.backDay).toBe(15);
  });

  it('rédige la ligne pour le plugin, en français et en anglais', async () => {
    const i18n = i18next.createInstance();
    await i18n.init({ lng: 'fr', resources: { fr: { translation: fr }, en: { translation: en } }, interpolation: { escapeValue: false } });
    const tl = timelineOf([{ gameDate: '2029-10-10', data: today }], { starters: ['3'] })!;
    const d = inGameTime(i18n.t, { timeline: tl, snapshot: today, club: 'Hertha', issues: [] }, 'fr');
    expect(d.date).toContain('10 octobre 2029');
    expect(d.date).toContain('jour de match');
    expect(d.dayLabels).toHaveLength(35);
    expect(d.dayLabels[10]).toBe('M 10');
    expect(d.matches[0]).toMatchObject({ day: 10, title: 'Kickers', tone: 'next' });
    expect(d.matches[1]!.tone).toBe('future');
    expect(d.players.find((p) => p.id === '1')!.note).toBe('forme 74 : à ménager');
    expect(d.players.find((p) => p.id === '2')!.out).toEqual({ from: 10, to: 15 });
    expect(d.players.find((p) => p.id === '3')!.tone).toBe('bad');
    const lanes = Object.fromEntries(d.lanes.map((l) => [l.label, l.items]));
    expect(lanes['Échéances']!.some((i) => i.text === 'Engels de retour' || i.text === 'Sven Engels de retour')).toBe(true);
    expect(lanes['Échéances']!.some((i) => i.text.includes('Gersbeck'))).toBe(true);
    expect(lanes['Argent']!.map((i) => i.text).join(' ')).toMatch(/transferts 19,1.M €.*236K € p\/m.*projection fin de saison -5,8.M €/);
    const e = inGameTime(i18n.getFixedT('en'), { timeline: tl, snapshot: today, club: 'Hertha', issues: [] }, 'en');
    expect(e.ui.zooms).toEqual(['Match', 'Day', 'Weeks', 'Season', 'Career']);
    expect(e.players.find((p) => p.id === '1')!.note).toBe('condition 74: rest him');
  });

  it('les deux langues ont les mêmes textes', () => {
    const keys = (o: unknown, pre = ''): string[] => (o && typeof o === 'object' ? Object.entries(o).flatMap(([k, v]) => keys(v, `${pre}${k}.`)) : [pre]);
    expect(keys((fr as any).ingameToday.time)).toEqual(keys((en as any).ingameToday.time));
    expect(readFileSync(new URL('../src/lib/time-ingame.ts', import.meta.url), 'utf8')).not.toMatch(/'ex\.'/);
  });
});

describe('couleur du club pour le halo', () => {
  it('prend la couleur la plus vive, pas le blanc', async () => {
    const { clubTint } = await import('../src/lib/today-ingame');
    expect(clubTint({ couleur1: 'RGBA(248, 248, 248, 255)', couleur2: 'RGBA(0, 88, 152, 255)', couleur3: 'RGBA(40, 96, 160, 255)' })).toBe('#005898');
    expect(clubTint({ couleur1: 'RGBA(255, 255, 255, 255)' })).toBe('');
    expect(clubTint(undefined)).toBe('');
  });
});
