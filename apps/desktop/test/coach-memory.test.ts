import { FOLLOW_UP_SHOWN_DAYS, judgeMemory, memoryFollowUps, starterMemoryKey, type CoachMemory, type FmPlayer } from '@fm-immersion/module-fm';
import { fmCoachMemory } from '@fm-immersion/module-fm/schema';
import { eq } from 'drizzle-orm';
import i18next from 'i18next';
import { describe, expect, it } from 'vitest';
import en from '../src/i18n/en.json';
import fr from '../src/i18n/fr.json';
import { followUpText } from '../src/lib/coach-memory';
import { savesRepo } from '../src/lib/saves';
import { memoryDb } from './memory-db';

const player = (id: string, name: string, apps: number, avgRating: number | null) => ({ id, name, apps, avgRating }) as unknown as FmPlayer;

const context = { pos: 'DC', starterId: '1', starterName: 'Morel', betterId: '2', betterName: 'Durand', starterFit: 12.1, betterFit: 14.3, starterApps: 5, betterApps: 2 };
const memory = (choice: CoachMemory['choice'], over: Partial<CoachMemory> = {}): CoachMemory => ({
  key: starterMemoryKey(context, '2029-08-12'),
  kind: 'starter',
  choice,
  gameDate: '2029-08-12',
  context,
  reviewedAt: null,
  outcome: null,
  ...over,
});

describe('mémoire du pourquoi', () => {
  it('ne juge pas trop tôt : trois semaines et trois matchs', () => {
    const players = [player('1', 'Morel', 9, 7.2)];
    expect(judgeMemory(memory('kept'), players, '2029-08-30')).toBeNull();
    expect(judgeMemory(memory('kept'), [player('1', 'Morel', 7, 7.2)], '2029-09-20')).toBeNull();
    expect(judgeMemory(memory('kept'), players, '2029-09-20')).not.toBeNull();
  });

  it("le coach a gardé son titulaire : l'adjoint reconnaît son erreur ou maintient son avis", () => {
    expect(judgeMemory(memory('kept'), [player('1', 'Morel', 9, 7.1)], '2029-09-20')).toMatchObject({ outcome: 'coachRight', tone: 'good', games: 4, rating: 7.1 });
    expect(judgeMemory(memory('kept'), [player('1', 'Morel', 9, 6.4)], '2029-09-20')).toMatchObject({ outcome: 'maintain', tone: 'warn' });
    // Ni bon ni mauvais : rien de net à dire.
    expect(judgeMemory(memory('kept'), [player('1', 'Morel', 9, 6.75)], '2029-09-20')).toBeNull();
  });

  it("le coach a suivi le conseil : il a payé, ou l'adjoint dit qu'il s'est trompé", () => {
    expect(judgeMemory(memory('followed'), [player('2', 'Durand', 6, 7.0)], '2029-09-20')).toMatchObject({ outcome: 'paidOff', games: 4 });
    expect(judgeMemory(memory('followed'), [player('2', 'Durand', 6, 6.2)], '2029-09-20')).toMatchObject({ outcome: 'adjointWrong', tone: 'warn' });
  });

  it('un joueur parti ou sans note ne donne rien', () => {
    expect(judgeMemory(memory('kept'), [], '2029-09-20')).toBeNull();
    expect(judgeMemory(memory('kept'), [player('1', 'Morel', 9, null)], '2029-09-20')).toBeNull();
  });

  it("une conclusion est tirée une fois, reste affichée dix jours, puis l'adjoint se tait", () => {
    const players = [player('1', 'Morel', 9, 7.1)];
    const first = memoryFollowUps([memory('kept')], players, '2029-09-20');
    expect(first.shown).toHaveLength(1);
    expect(first.toMark).toEqual([{ key: memory('kept').key, outcome: 'coachRight' }]);
    const marked = memory('kept', { reviewedAt: '2029-09-20', outcome: 'coachRight' });
    const later = memoryFollowUps([marked], players, '2029-09-25');
    expect(later.shown).toHaveLength(1);
    expect(later.toMark).toHaveLength(0);
    // La conclusion ne change plus, même si la note a baissé entre-temps.
    expect(memoryFollowUps([marked], [player('1', 'Morel', 11, 6.3)], '2029-09-27').shown[0]).toMatchObject({ outcome: 'coachRight', tone: 'good' });
    const d = new Date(Date.UTC(2029, 8, 20 + FOLLOW_UP_SHOWN_DAYS + 1)).toISOString().slice(0, 10);
    expect(memoryFollowUps([marked], players, d).shown).toHaveLength(0);
  });

  it('les phrases existent en français et en anglais, sans variable oubliée', async () => {
    for (const [lang, res] of [['fr', fr], ['en', en]] as const) {
      const i = i18next.createInstance();
      await i.init({ lng: lang, resources: { [lang]: { translation: res } } });
      for (const outcome of ['maintain', 'coachRight', 'paidOff', 'adjointWrong'] as const) {
        const text = followUpText(i.t, { key: 'k', outcome, tone: 'good', decidedOn: '2029-08-12', starter: 'Morel', better: 'Durand', games: 4, rating: 7.14 }, lang);
        expect(text).toContain('Morel');
        expect(text).toContain('Durand');
        expect(text).not.toContain('{{');
        expect(text).toContain(lang === 'fr' ? '7,14' : '7.14');
      }
    }
  });

  it('la table garde une décision par clé et par carrière, et son issue', async () => {
    const db = memoryDb();
    const save = await savesRepo(db as never).create({ gameId: 'fm', name: 'Hertha', gameVersion: '27.2' });
    const m = memory('kept');
    const row = { saveId: save.id, key: m.key, kind: m.kind, choice: m.choice, gameDate: m.gameDate, context, reviewedAt: null, outcome: null, decidedAt: '2026-12-19T12:00:00.000Z' };
    await db.insert(fmCoachMemory).values(row);
    // Même clé : le coach change d'avis le même jour, la ligne est remplacée.
    await db
      .insert(fmCoachMemory)
      .values({ ...row, choice: 'followed' })
      .onConflictDoUpdate({ target: [fmCoachMemory.saveId, fmCoachMemory.key], set: { choice: 'followed' } });
    await db.update(fmCoachMemory).set({ reviewedAt: '2029-09-20', outcome: 'paidOff' }).where(eq(fmCoachMemory.saveId, save.id));
    const rows = await db.select().from(fmCoachMemory).where(eq(fmCoachMemory.saveId, save.id));
    expect(rows).toHaveLength(1);
    expect(rows[0]).toMatchObject({ choice: 'followed', outcome: 'paidOff', reviewedAt: '2029-09-20', context: { starterName: 'Morel', betterApps: 2 } });
  });
});
