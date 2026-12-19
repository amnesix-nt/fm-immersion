import { describe, expect, it } from 'vitest';
import { clubIdentity, identityCheck, type FmSnapshot } from '../src';

const snap = {
  schema: 1,
  game: 'fm27',
  club: 'Hertha',
  gameDate: '2029-10-10',
  players: [],
  custom: {
    club: {
      cultureBoard:
        "Recruter des joueurs basés en \u0001AwAAAC\u0002Allemagne\u0001\nRecruter des joueurs \u0001AwAAAC\u0002allemands\u0001\nRecruter des joueurs de moins de 23 ans pour l'équipe première\nFormer des jeunes à l'aide du système de formation du club",
    },
  },
} as unknown as FmSnapshot;

describe("identité du club", () => {
  it('nettoie les lignes de la culture du club', () => {
    expect(clubIdentity(snap)).toEqual([
      'Recruter des joueurs basés en Allemagne',
      'Recruter des joueurs allemands',
      "Recruter des joueurs de moins de 23 ans pour l'équipe première",
      "Former des jeunes à l'aide du système de formation du club",
    ]);
  });

  it("juge l'âge et la nationalité, et rien de ce qu'elle ne sait pas lire", () => {
    const lines = clubIdentity(snap);
    const known = ['allemand', 'italien', 'turc'];
    expect(identityCheck(lines, { age: 21, nationality: 'allemand' }, known).map((r) => r.ok)).toEqual([null, true, true, null]);
    expect(identityCheck(lines, { age: 21, nationality: 'allemand' }, known).map((r) => r.kind)).toEqual(['other', 'nationality', 'age', 'other']);
    expect(identityCheck(lines, { age: 27, nationality: 'italien' }, known).map((r) => r.ok)).toEqual([null, false, false, null]);
    expect(identityCheck(lines, { age: null, nationality: null }, known).map((r) => r.ok)).toEqual([null, null, null, null]);
  });

  it('sans culture lue, aucune ligne', () => {
    expect(clubIdentity({ ...snap, custom: {} } as unknown as FmSnapshot)).toEqual([]);
  });
});
