import { breakingNews, gazetteIssues, nextMatchOf, type BreakingNews, type GazetteIssue, type NextMatch } from '@fm-immersion/module-fm';
import { invoke } from '@tauri-apps/api/core';
import type { TFunction } from 'i18next';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { useCareer, useCareerStore, type BriefLine, type XiLine } from './career';
import { useHistory } from './fm-cache';
import { useFmFolder } from './fm-sync';
import { breakingText } from './breaking-page';
import { storyText } from './gazette-text';

/**
 * Accueil FM Immersion dans FM27 (skin « Jour de match », plugin 0.10.0) : FM Immersion dépose dans le dossier du plugin
 * (`fmimmersion-aujourdhui.json`, format fmi-aujourdhui/2) tout ce qu'il faut, déjà rédigé : le briefing de l'adjoint,
 * la gazette (une et articles), les dépêches récentes, l'avant-match et l'affiche du prochain match (`poster`, lu à
 * partir du plugin 0.10.0, ignoré avant) et le onze avec le verdict de l'adjoint (`squad`, plugin 0.11.0). Le plugin
 * l'affiche dans les écrans du jeu : « Jour de match » au centre du Portail, « Ton onze » en tête de l'Effectif. Rien
 * n'est envoyé au jeu, rien ne revient.
 */

/** Le panneau n'a pas d'ascenseur : il doit tenir à l'écran. Le plugin applique les mêmes bornes. */
const MAX_ITEMS = 8;
const MAX_OTHERS = 3;
const MAX_LEDE = 320;
const MAX_STORIES = 6;
const MAX_BODY = 420;
const MAX_BREAKING = 5;
/** Dépêches montrées : celles des trois dernières semaines de jeu. */
const BREAKING_DAYS = 21;

export interface InGameToday {
  format: 'fmi-aujourdhui/2';
  key: string;
  heading: string;
  sub: string;
  brief: { title: string; empty: string; items: { tone: BriefLine['tone']; text: string }[] };
  gazette: {
    label: string;
    title: string;
    lede: string;
    also: string;
    others: string[];
    /** Articles du numéro, une comprise, pour l'onglet Gazette (page par page). */
    stories: { title: string; body: string }[];
  } | null;
  breaking: { title: string; empty: string; items: { tag: string; title: string; body: string; date: string; tone: 'good' | 'bad' | 'info' }[] };
  match: { tag: string; headline: string; when: string; rows: { label: string; value: string }[]; threat: string } | null;
  /** Affiche de l'accueil : les deux clubs (le nôtre en ambre), les étiquettes et les deux hommes du match. */
  poster: {
    top: string;
    bottom: string;
    mine: 'top' | 'bottom';
    chips: string[];
    us: InGameFace | null;
    them: InGameFace | null;
  } | null;
  /** Le onze du prochain match pour l'écran Effectif du jeu (plugin 0.11.0) : portraits et verdict de l'adjoint ; numéro de maillot pour le plugin 0.12.0. */
  squad: { title: string; players: { pos: string; name: string; line: string; tone: XiLine['tone']; face: string; num: number }[] } | null;
  ui: {
    close: string;
    hint: string;
    tabs: { today: string; home: string; gazette: string; breaking: string; match: string };
    wire: string;
    gameView: string;
    prev: string;
    next: string;
    page: string;
    gazetteEmpty: string;
    matchEmpty: string;
  };
}

/** Un homme du match : `face` est le chemin de sa photo sur le PC (pack de visages), vide sans photo. */
export interface InGameFace {
  label: string;
  name: string;
  line: string;
  face: string;
}

const clip = (s: string, n: number) => (s.length > n ? `${s.slice(0, n - 1).trimEnd()}…` : s);

const dateLabel = (iso: string, lang?: string) =>
  /^\d{4}-\d{2}-\d{2}/.test(iso) ? new Intl.DateTimeFormat(lang, { dateStyle: 'full', timeZone: 'UTC' }).format(new Date(`${iso.slice(0, 10)}T00:00:00Z`)) : '';

const flat = (s: string) => s.replace(/\s+/g, ' ').trim();

const breakingTone = (n: BreakingNews): 'good' | 'bad' | 'info' => (n.kind === 'signing' ? 'good' : n.kind === 'injury' ? 'bad' : 'info');

/** Avant-match : adversaire, lieu, échéance et rapport du jeu, en lignes « étiquette : valeur ». */
function matchBlock(t: TFunction, m: NextMatch | null): InGameToday['match'] {
  if (!m) return null;
  const rank = (n: number) => (n === 1 ? t('bigmatch.rank1') : t('bigmatch.rank', { n }));
  const rows: { label: string; value: string }[] = [];
  if (m.competition) rows.push({ label: t('ingameToday.match.competition'), value: m.competition });
  if (m.home != null) rows.push({ label: t('ingameToday.match.venue'), value: m.home ? t('ingameToday.match.home') : t('ingameToday.match.away') });
  if (m.position && m.opponentPosition)
    rows.push({ label: t('ingameToday.match.table'), value: t('ingameToday.match.tableValue', { us: rank(m.position), them: rank(m.opponentPosition) }) });
  if (m.opponentManager) rows.push({ label: t('ingameToday.match.manager'), value: m.opponentManager });
  if (m.ourScorer) rows.push({ label: t('ingameToday.match.ourScorer'), value: `${m.ourScorer.name} (${t('bigmatch.ourScorer', { count: m.ourScorer.goals })})` });
  if (m.theirScorer)
    rows.push({
      label: t('ingameToday.match.theirScorer'),
      value: m.theirScorer.goals != null ? `${m.theirScorer.name} (${t('bigmatch.theirScorer', { count: m.theirScorer.goals })})` : m.theirScorer.name,
    });
  return {
    tag: m.kind ? t(`bigmatch.tag.${m.kind}`) : m.friendly ? t('ingameToday.match.friendly') : t('ingameToday.match.next'),
    headline: m.home === false ? `${m.opponent} – ${m.club}` : `${m.club} – ${m.opponent}`,
    when: m.inDays === 0 ? t('bigmatch.today') : t('bigmatch.inDays', { count: m.inDays }),
    rows,
    threat: m.threat ?? '',
  };
}

/** L'affiche : l'équipe qui reçoit en haut, étiquettes courtes, notre buteur et le leur. */
function posterBlock(t: TFunction, m: NextMatch | null, ourFace: string): InGameToday['poster'] {
  if (!m) return null;
  const away = m.home === false;
  const rank = (n: number) => (n === 1 ? t('bigmatch.rank1') : t('bigmatch.rank', { n }));
  const chips: string[] = [];
  if (m.competition) chips.push(m.competition);
  if (m.home != null) chips.push(m.home ? t('ingameToday.match.home') : t('ingameToday.match.away'));
  if (m.position && m.opponentPosition) chips.push(t('ingameToday.match.tableValue', { us: rank(m.position), them: rank(m.opponentPosition) }));
  return {
    top: away ? m.opponent : m.club,
    bottom: away ? m.club : m.opponent,
    mine: away ? 'bottom' : 'top',
    chips,
    us: m.ourScorer
      ? { label: t('ingameToday.poster.us'), name: m.ourScorer.name, line: t('bigmatch.ourScorer', { count: m.ourScorer.goals }), face: ourFace }
      : null,
    them: m.theirScorer
      ? {
          label: t('ingameToday.poster.them'),
          name: m.theirScorer.name,
          line: m.theirScorer.goals != null ? t('bigmatch.theirScorer', { count: m.theirScorer.goals }) : '',
          face: '',
        }
      : null,
  };
}

/** Le panneau tel que le plugin l'affiche, dans la langue du joueur. */
export function inGameToday(
  t: TFunction,
  input: { saveId: string; gameDate: string; club: string; brief: BriefLine[]; issue: GazetteIssue | null; breaking?: BreakingNews[]; match?: NextMatch | null; ourFace?: string; xi?: XiLine[]; faces?: Record<string, string> },
  lang?: string,
): InGameToday {
  const { issue } = input;
  let gazette: InGameToday['gazette'] = null;
  if (issue) {
    const une = storyText(t, issue.club, issue.headline, lang);
    gazette = {
      label: `${t('layout.today.gazette', { club: issue.club })} · ${t('gazette.issue', { number: issue.number })}`,
      title: issue.written?.title || une.title,
      lede: clip((issue.written?.article || une.body || '').replace(/\s+/g, ' ').trim(), MAX_LEDE),
      also: t('layout.today.also'),
      others: issue.stories
        .filter((x) => x !== issue.headline)
        .slice(0, MAX_OTHERS)
        .map((x) => storyText(t, issue.club, x, lang).title),
      stories: [issue.headline, ...issue.stories.filter((x) => x !== issue.headline)].slice(0, MAX_STORIES).map((x, i) => {
        const st = storyText(t, issue.club, x, lang);
        // La une garde l'article rédigé (par l'IA s'il y en a un), les autres leur texte calculé.
        const body = i === 0 ? issue.written?.article || st.body || '' : st.body || '';
        return { title: i === 0 ? (issue.written?.title || st.title) : st.title, body: clip(flat(body), MAX_BODY) };
      }),
    };
  }
  const since = input.gameDate.slice(0, 10);
  const cutoff = /^\d{4}-\d{2}-\d{2}$/.test(since) ? new Date(Date.parse(`${since}T00:00:00Z`) - BREAKING_DAYS * 86_400_000).toISOString().slice(0, 10) : '';
  const breaking = (input.breaking ?? [])
    .filter((n) => n.date.slice(0, 10) >= cutoff)
    .slice(0, MAX_BREAKING)
    .map((n) => {
      const b = breakingText(t, n, lang);
      return { tag: b.tag, title: b.title, body: clip(flat(`${b.body} ${b.weight}`), MAX_BODY), date: b.date, tone: breakingTone(n) };
    });
  const date = dateLabel(input.gameDate, lang);
  return {
    format: 'fmi-aujourdhui/2',
    key: `${input.saveId}|${input.gameDate}|${issue?.number ?? 0}`,
    heading: t('ingameToday.heading'),
    sub: [input.club, date].filter(Boolean).join(' · '),
    brief: {
      title: t('fm.brief.word'),
      empty: t('ingameToday.empty'),
      items: input.brief.slice(0, MAX_ITEMS).map((b) => ({ tone: b.tone, text: b.text })),
    },
    gazette,
    breaking: { title: t('ingameToday.tabs.breaking'), empty: t('ingameToday.breakingEmpty'), items: breaking },
    match: matchBlock(t, input.match ?? null),
    poster: posterBlock(t, input.match ?? null, input.ourFace ?? ''),
    squad: input.xi?.length
      ? { title: t('ingameToday.squad.title'), players: input.xi.slice(0, 11).map((x) => ({ pos: x.pos, name: x.name, line: x.line, tone: x.tone, face: input.faces?.[x.id] ?? '', num: x.num ?? 0 })) }
      : null,
    ui: {
      close: t('ingameToday.close'),
      hint: t('ingameToday.hint'),
      wire: t('ingameToday.wire'),
      gameView: t('ingameToday.gameView'),
      tabs: { today: t('ingameToday.tabs.today'), home: t('ingameToday.tabs.home'), gazette: t('ingameToday.tabs.gazette'), breaking: t('ingameToday.tabs.breaking'), match: t('ingameToday.tabs.match') },
      prev: t('ingameToday.prev'),
      next: t('ingameToday.next'),
      page: t('ingameToday.page', { n: '{{n}}', total: '{{total}}' }),
      gazetteEmpty: t('ingameToday.gazetteEmpty'),
      matchEmpty: t('ingameToday.match.empty'),
    },
  };
}

/** Monté une fois pour toute l'appli : réécrit le panneau quand le briefing ou la gazette changent. */
const NO_BRIEF: BriefLine[] = [];
const NO_XI: XiLine[] = [];
const NO_FACES: Record<string, string> = {};

export function useTodayInGame() {
  const { t, i18n } = useTranslation();
  const lang = i18n.resolvedLanguage;
  const { saveId } = useCareer();
  const folder = useFmFolder(saveId);
  const { data: history = [] } = useHistory(saveId);
  // Le briefing est calculé par l'accueil (`FmBriefing`), qui le range ici avec sa date de jeu.
  const brief = useCareerStore((s) => s.brief);
  const issue = useMemo(() => gazetteIssues(history)[0] ?? null, [history]);
  const breaking = useMemo(() => breakingNews(history), [history]);
  const last = history.at(-1);
  const match = useMemo(() => (last ? nextMatchOf(last.data) : null), [last]);
  // Photo de notre buteur : le plugin la lit lui-même, on ne lui donne que le chemin du fichier.
  const scorerId = match?.ourScorer?.id ?? '';
  const [face, setFace] = useState({ id: '', path: '' });
  useEffect(() => {
    if (!folder || !scorerId) return;
    let live = true;
    invoke<string | null>('fm_face_path', { folder, id: String(scorerId) })
      .then((path) => live && setFace({ id: scorerId, path: path ?? '' }))
      .catch(() => live && setFace({ id: scorerId, path: '' }));
    return () => {
      live = false;
    };
  }, [folder, scorerId]);
  const ourFace = face.id === scorerId ? face.path : '';
  // Le onze (rangé par la Feuille du jour) et la photo de chacun, pour l'écran Effectif du jeu.
  const xiState = useCareerStore((s) => s.xi);
  const xi = saveId && xiState.at.split('|')[0] === saveId ? xiState.items : NO_XI;
  const xiIds = xi.map((x) => x.id).join(',');
  const [faces, setFaces] = useState<{ ids: string; paths: Record<string, string> }>({ ids: '', paths: {} });
  useEffect(() => {
    if (!folder || !xiIds) return;
    let live = true;
    Promise.all(
      xiIds.split(',').map((id) =>
        invoke<string | null>('fm_face_path', { folder, id })
          .then((path) => [id, path ?? ''] as const)
          .catch(() => [id, ''] as const),
      ),
    ).then((all) => live && setFaces({ ids: xiIds, paths: Object.fromEntries(all) }));
    return () => {
      live = false;
    };
  }, [folder, xiIds]);
  const xiFaces = faces.ids === xiIds ? faces.paths : NO_FACES;
  // Sans briefing du jour (Feuille du jour pas encore ouverte), on écrit quand même la date, la gazette, les dépêches et
  // l'avant-match du dernier relevé : FM27 ne doit jamais montrer une vieille partie.
  const [briefSave, briefDate] = brief.at.split('|');
  const fresh = !!saveId && briefSave === saveId && !!briefDate;
  const gameDate = fresh ? briefDate! : (last?.gameDate ?? '');
  const ready = !!saveId && !!gameDate;
  const items = fresh ? brief.items : NO_BRIEF;
  const json = useMemo(
    () =>
      ready
        ? JSON.stringify(inGameToday(t, { saveId, gameDate, club: last?.data.club ?? issue?.club ?? '', brief: items, issue, breaking, match, ourFace, xi, faces: xiFaces }, lang), null, 1)
        : undefined,
    [ready, t, saveId, gameDate, last, issue, items, breaking, match, ourFace, xi, xiFaces, lang],
  );
  const written = useRef<string | undefined>(undefined);
  useEffect(() => {
    if (!folder || json === undefined || json === written.current) return;
    invoke('fm_write_today', { folder, json })
      .then(() => (written.current = json))
      .catch((e) => console.warn('Panneau Aujourd’hui pour FM27 :', e));
  }, [folder, json]);
  useEffect(() => {
    written.current = undefined;
  }, [folder, saveId]);
}
