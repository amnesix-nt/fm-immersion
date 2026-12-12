import { describe, expect, it } from 'vitest';
import { buildTrainingWeek, FM27_SESSION_CODE, fm27ScheduleDays, fm27ScheduleName, fm27TrainingRequest, fm27WeeksToPlace, fm27PlacementName, parseFm27TrainingAnswer, SESSIONS, type SessionId } from '../src';

const VALID = (c: number) => (c >= 0 && c <= 7) || (c >= 100 && c <= 108) || (c >= 200 && c <= 203) || (c >= 300 && c <= 304) || c === 400 || c === 401 || c === 500;

describe('programme d’équipe pour FM27', () => {
  it('chaque séance de l’appli a un code que FM27 affiche', () => {
    for (const s of Object.keys(SESSIONS) as SessionId[]) expect(VALID(FM27_SESSION_CODE[s]), s).toBe(true);
  });

  it('7 jours de 3 créneaux, match au milieu, repos pour les créneaux vides', () => {
    const w = buildTrainingWeek({ monday: '2026-10-05', phase: 'A', week: 1, matchDays: [5] });
    const days = fm27ScheduleDays(w);
    expect(days).toHaveLength(7);
    for (const d of days) expect(d).toHaveLength(3);
    expect(days[5]).toEqual([300, 500, 300]);
    expect(days.flat().every(VALID)).toBe(true);
    const mon = w.days.find((d) => d.weekday === 0)!;
    expect(days[0]).toEqual(mon.sessions.map((s) => (s ? FM27_SESSION_CODE[s] : 300)));
  });

  it('nom du programme : lundi de la semaine', () => {
    expect(fm27ScheduleName('2026-09-28')).toBe('FM Immersion - 28/09');
  });

  it('demande de pose au plugin : programme, lundi et clé propre au clic', () => {
    const a = JSON.parse(fm27TrainingRequest('2027-02-15', '2026-12-12T12:00:00Z'));
    expect(a).toMatchObject({ format: 'fmi-entrainement/1', schedule: 'FM Immersion - 15/02', monday: '2027-02-15' });
    const b = JSON.parse(fm27TrainingRequest('2027-02-15', '2026-12-12T12:05:00Z'));
    expect(b.key).not.toBe(a.key);
  });

  it('compte rendu du plugin : seulement celui de la demande en cours', () => {
    const week = Array.from({ length: 28 }, (_, i) => `t${i}`);
    const raw = JSON.stringify({ format: 'fmi-entrainement-reponse/1', key: 'k1', status: 'ok', step: 'vérification', message: 'posé', weekBefore: week, weekAfter: null, plugin: '0.7.0' });
    expect(parseFm27TrainingAnswer(raw, 'k1')).toMatchObject({ status: 'ok', message: 'posé', weekBefore: week, weekAfter: null, plugin: '0.7.0' });
    expect(parseFm27TrainingAnswer(raw, 'k2')).toBeNull();
    expect(parseFm27TrainingAnswer(raw.replace('"ok"', '"bizarre"'), 'k1')).toBeNull();
    expect(parseFm27TrainingAnswer('pas du json', 'k1')).toBeNull();
  });

  it('semaines à poser : jamais posées ou changées, avec un nouveau nom si le contenu a changé', () => {
    const a = [[300, 300, 300]];
    const b = [[300, 500, 300]];
    const placed = { '2027-02-15': { days: JSON.stringify(a), name: 'FM Immersion - 15/02' } };
    expect(fm27PlacementName('2027-02-15', a, placed['2027-02-15'])).toBe('FM Immersion - 15/02');
    expect(fm27PlacementName('2027-02-15', b, placed['2027-02-15'])).toBe('FM Immersion - 15/02 (2)');
    expect(fm27PlacementName('2027-02-15', a, { days: JSON.stringify(b), name: 'FM Immersion - 15/02 (2)' })).toBe('FM Immersion - 15/02 (3)');
    const todo = fm27WeeksToPlace(
      [
        { monday: '2027-02-15', days: a },
        { monday: '2027-02-22', days: b },
      ],
      placed,
    );
    expect(todo).toEqual([{ monday: '2027-02-22', days: b, name: 'FM Immersion - 22/02' }]);
    expect(fm27WeeksToPlace([{ monday: '2027-02-15', days: b }], placed)[0]!.name).toBe('FM Immersion - 15/02 (2)');
  });
});
