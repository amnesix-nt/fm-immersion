import type { GazetteIssue } from '@fm-immersion/module-fm';
import i18next from 'i18next';
import { describe, expect, it } from 'vitest';
import en from '../src/i18n/en.json';
import fr from '../src/i18n/fr.json';
import { inGameToday, rejectedIds } from '../src/lib/today-ingame';

const story = (title: string) => ({ kind: 'custom', params: { title } }) as unknown as GazetteIssue['headline'];

describe('panneau « Aujourd’hui » dans FM27', () => {
  it('rédige le briefing et la une pour le plugin, bornés pour tenir à l’écran', async () => {
    const i18n = i18next.createInstance();
    await i18n.init({ lng: 'fr', resources: { fr: { translation: fr }, en: { translation: en } }, interpolation: { escapeValue: false } });
    const brief = Array.from({ length: 12 }, (_, i) => ({ key: `k${i}`, view: 'squad', tone: 'warn' as const, text: `Message ${i}`, action: 'Voir' }));
    const headline = story('Une');
    const issue = {
      number: 7,
      club: 'Dender',
      headline,
      stories: [headline, story('A'), story('B'), story('C'), story('D')],
      written: { title: 'Dender renverse Genk', article: 'x'.repeat(1000) },
    } as unknown as GazetteIssue;
    const d = inGameToday(i18n.t, { saveId: 's1', gameDate: '2026-08-15', club: 'Dender', brief, issue }, 'fr');
    expect(d.format).toBe('fmi-aujourdhui/2');
    expect(d.key).toBe('s1|2026-08-15|7');
    expect(d.sub).toContain('Dender');
    expect(d.sub).toContain('2026');
    expect(d.brief.items).toHaveLength(8);
    expect(d.brief.items[0]).toEqual({ tone: 'warn', text: 'Message 0' });
    expect(d.gazette?.title).toBe('Dender renverse Genk');
    expect(d.gazette?.label).toContain('7');
    expect(d.gazette!.lede.length).toBeLessThanOrEqual(320);
    expect(d.gazette?.others).toHaveLength(3);
    expect(d.gazette?.stories).toHaveLength(5);
    expect(d.gazette?.stories[0]!.title).toBe('Dender renverse Genk');
    expect(d.gazette!.stories[0]!.body.length).toBeLessThanOrEqual(420);
    expect(d.ui.page).toBe('{{n}} / {{total}}');
    expect(d.match).toBeNull();
    expect(d.poster).toBeNull();
    expect(d.breaking.items).toEqual([]);
    for (const s of [d.heading, d.brief.title, d.brief.empty, d.ui.close, d.ui.hint, d.gazette!.also]) expect(s).not.toMatch(/^(ingameToday|fm|layout)\./);
  });

  it('sans gazette ni message, le panneau le dit simplement', async () => {
    const i18n = i18next.createInstance();
    await i18n.init({ lng: 'en', resources: { en: { translation: en } }, interpolation: { escapeValue: false } });
    const d = inGameToday(i18n.t, { saveId: 's1', gameDate: '2026-08-15', club: '', brief: [], issue: null }, 'en');
    expect(d.gazette).toBeNull();
    expect(d.brief.items).toEqual([]);
    expect(d.brief.empty).toBe('Nothing urgent today, boss.');
    expect(d.key).toBe('s1|2026-08-15|0');
  });

  it('onglets Dépêches et Avant-match : récentes seulement, lignes de formulaire', async () => {
    const i18n = i18next.createInstance();
    await i18n.init({ lng: 'fr', resources: { fr: { translation: fr } }, interpolation: { escapeValue: false } });
    const news = (date: string, kind: 'signing' | 'injury') =>
      ({ kind, date, club: 'Dender', id: '1', name: 'Jean Test', age: 24, position: 'BU', rank: 2, injury: 'Entorse', days: 30 }) as const;
    const match = {
      kind: 'rival' as const,
      friendly: false,
      date: '2026-08-18',
      inDays: 3,
      club: 'Dender',
      opponent: 'Genk',
      competition: 'Pro League',
      home: false,
      position: 4,
      opponentPosition: 5,
      opponentManager: 'Thorsten Fink',
      ourScorer: { id: '1', name: 'Jean Test', goals: 6 },
      theirScorer: { name: 'Tolu', goals: 9 },
      threat: 'Ce match s’annonce disputé.',
    };
    const d = inGameToday(
      i18n.t,
      { saveId: 's1', gameDate: '2026-08-15', club: 'Dender', brief: [], issue: null, breaking: [news('2026-08-10', 'signing'), news('2026-06-01', 'injury')], match, ourFace: 'C:\\faces\\1.png' },
      'fr',
    );
    expect(d.breaking.items).toHaveLength(1);
    expect(d.breaking.items[0]!.tone).toBe('good');
    expect(d.match?.headline).toBe('Genk – Dender');
    expect(d.match?.when).toBe('Dans 3 jours');
    expect(d.match?.rows.map((r) => r.label)).toEqual(['Compétition', 'Lieu', 'Classement', 'Leur entraîneur', 'Notre buteur', 'Leur buteur']);
    expect(d.match?.rows[2]!.value).toBe('4e contre 5e');
    expect(d.match?.threat).toContain('disputé');
    // Affiche de l'accueil : à l'extérieur, l'adversaire en haut et notre club en bas (en ambre).
    expect(d.poster).toMatchObject({ top: 'Genk', bottom: 'Dender', mine: 'bottom', chips: ['Pro League', 'À l\'extérieur', '4e contre 5e'] });
    expect(d.poster?.us).toEqual({ label: 'Notre homme en forme', name: 'Jean Test', line: expect.stringContaining('6'), face: 'C:\\faces\\1.png' });
    expect(d.poster?.them?.name).toBe('Tolu');
    expect(d.poster?.them?.face).toBe('');
    expect(d.ui.tabs.home).toBe('Jour de match');
  });
});

describe('choix de recrutement faits dans FM27', () => {
  it('ne garde que des identifiants de joueurs, sans le « t » des cibles', () => {
    expect(rejectedIds('{"format":"fmi-recrutement-choix/1","rejected":["t123","456","t123","x","../a"],"watch":["t9"]}')).toEqual(['123', '456']);
    expect(rejectedIds('{"format":"autre","rejected":["t1"]}')).toEqual([]);
    expect(rejectedIds('pas du json')).toEqual([]);
    expect(rejectedIds(null)).toEqual([]);
  });
});
