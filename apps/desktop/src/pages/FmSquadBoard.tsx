import { matchStats, officialResults, POS_LABEL, ratingsByPlayer, STAT_METRICS, statsBoard, type FmPlayer, type FmSnapshot, type Line, type StatKey } from '@fm-immersion/module-fm';
import { useContext, useMemo, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Face } from '../components/Face';
import { PlayerSheetContext } from './FmUi';

/*
 * Effectif professionnel (maquette du joueur, 14/11/2026, passée au papier « Feuille de match » le 12/12/2026) : filtres par ligne, liste courte (numéro, joueur, poste, forme sur les 5 derniers matchs, dernière
 * note) et fiche du joueur choisi à droite (photo, matchs, buts, note moyenne, dernières notes). Le tableau complet reste
 * à un clic.
 */

const LINES: (Line | 'all')[] = ['all', 'GB', 'DEF', 'MIL', 'ATT'];

/**
 * Note du joueur sur 20 à son meilleur poste, telle que le jeu la calcule pour ses rôles (meilleur rôle avec ballon) ;
 * à défaut, la moyenne des attributs utiles au poste.
 */
function roleNote(p: FmPlayer): string {
  const nf = (v: number) => v.toLocaleString(undefined, { maximumFractionDigits: 1 });
  for (const pos of p.positions) {
    const ip = p.gameStars?.[pos]?.ip;
    const best = ip ? Math.max(...Object.values(ip).filter((v) => Number.isFinite(v))) : -Infinity;
    if (best > 0) {
      const role = Object.entries(ip!).find(([, v]) => v === best)?.[0];
      return `${nf(best)} / 20${role ? ` · ${role}` : ''}`;
    }
  }
  return p.level != null ? `${nf(p.level)} / 20` : '–';
}

/** Couleur d'une note de match : très bon, bon, moyen, faible. */
const tone = (r: number) => (r >= 7.2 ? 'bg-eau-fonce' : r >= 6.8 ? 'bg-eau-soutenu' : r >= 6.4 ? 'bg-orange' : 'bg-corail');

export function SquadBoard({ players, snap, history, club, onTable, onCompare }: { players: FmPlayer[]; snap: FmSnapshot; history: { gameDate: string; data: FmSnapshot }[]; club: string; onTable: () => void; onCompare: () => void }) {
  const { t, i18n } = useTranslation();
  const openSheet = useContext(PlayerSheetContext);
  const [line, setLine] = useState<Line | 'all'>('all');
  const numbers = useMemo(
    () =>
      new Map(
        ((Array.isArray(snap.players) ? snap.players : []) as { id?: unknown; squadNumber?: unknown }[]).flatMap((r) =>
          typeof r.squadNumber === 'number' && r.squadNumber >= 0 ? [[String(r.id), r.squadNumber] as const] : [],
        ),
      ),
    [snap],
  );
  // Notes des matchs officiels retrouvés, du plus ancien au plus récent (titularisations).
  const ratings = useMemo(() => ratingsByPlayer(officialResults(history)), [history]);
  // Ordre du jeu : gardiens, défenseurs, milieux, attaquants, puis le numéro.
  const order: Record<string, number> = { GB: 0, DEF: 1, MIL: 2, ATT: 3 };
  const list = useMemo(
    () =>
      players
        .filter((p) => line === 'all' || p.line === line)
        .sort((a, b) => (order[a.line ?? ''] ?? 9) - (order[b.line ?? ''] ?? 9) || (numbers.get(a.id) ?? 999) - (numbers.get(b.id) ?? 999)),
    // eslint-disable-next-line react-hooks/exhaustive-deps
    [players, line, numbers],
  );
  // Stats du Centre de données : relevé le plus récent qui en contient (le dernier peut être vide après une lecture ratée).
  const seasonStats = useMemo(() => {
    const sorted = [...history].sort((a, b) => b.gameDate.localeCompare(a.gameDate));
    for (const h of [{ gameDate: '', data: snap }, ...sorted]) {
      const m = matchStats(h.data);
      if ([...m.values()].some((x) => (x.minutes ?? 0) > 0)) return { at: h.gameDate, board: statsBoard(players, m) };
    }
    return null;
  }, [history, snap, players]);
  const [picked, setPicked] = useState<string | null>(null);
  const sel = list.find((p) => p.id === picked) ?? list.find((p) => (p.apps ?? 0) > 0) ?? list[0] ?? null;
  const nf2 = new Intl.NumberFormat(i18n.resolvedLanguage, { minimumFractionDigits: 2, maximumFractionDigits: 2 });
  const last = (p: FmPlayer) => (ratings.get(p.id) ?? []).slice(-5);
  const selLast = sel ? last(sel) : [];
  const money = new Intl.NumberFormat(i18n.resolvedLanguage, { style: 'currency', currency: 'EUR', notation: 'compact', maximumFractionDigits: 1 });
  const nf1 = new Intl.NumberFormat(i18n.resolvedLanguage, { maximumFractionDigits: 1 });
  const date = new Intl.DateTimeFormat(i18n.resolvedLanguage, { month: 'short', year: 'numeric' });
  // Fiche courte : niveau vu par le staff, état physique, moral, statut, contrat et argent ; « – » quand le jeu ne le donne pas.
  const details = (p: FmPlayer): [string, string, boolean][] => [
    // Vrai CA/PA lu dans le jeu (échelle fixe sur 200) quand il est lu ; sinon les étoiles du staff, relatives à l'effectif.
    p.ca != null
      ? ['caPa', `${p.ca} / ${p.pa ?? '?'}`, false]
      : ['level', p.stars?.current != null ? `${nf1.format(p.stars.current)} / ${p.stars.potential != null ? nf1.format(p.stars.potential) : '–'} ★` : '–', false],
    ['roleNote', roleNote(p), false],
    ['condition', p.condition != null ? `${Math.round(p.condition)} %` : '–', p.condition != null && p.condition < 85],
    ['sharpness', p.sharpness != null ? `${Math.round(p.sharpness)} %` : '–', p.sharpness != null && p.sharpness < 70],
    ['morale', p.morale ?? '–', false],
    ['goalsPerMatch', p.apps ? nf2.format((p.goals ?? 0) / p.apps) : '–', false],
    ['status', p.squadStatus ?? '–', false],
    ['contract', p.contractEnd ? date.format(new Date(p.contractEnd)) : '–', false],
    ['value', p.value ? money.format(p.value) : '–', false],
    ['wage', p.wage ? money.format(p.wage) : '–', false],
    ['foot', p.foot ?? '–', false],
    ['hierarchy', p.hierarchy ?? '–', false],
    ['personality', p.personality ?? '–', false],
  ];

  return (
    <section className="border-t-2 border-canard">
      <div className="flex flex-wrap items-baseline gap-x-6 gap-y-1 border-b border-canard/20 py-2">
        <h2 className="text-lg font-bold">
          {t('fm.squadBoard.title')} <span className="font-normal text-brun">· {t('fm.squadBoard.count', { count: players.length })}</span>
        </h2>
        <div className="flex flex-wrap gap-x-4" role="group">
          {LINES.map((l) => (
            <button
              key={l}
              type="button"
              onClick={() => setLine(l)}
              aria-pressed={line === l}
              className={`py-0.5 text-[0.95rem] ${line === l ? 'feuille-hl font-bold text-canard' : 'text-canard/65 hover:text-canard'}`}
            >
              {t(`fm.squadBoard.line.${l}`)}
            </button>
          ))}
        </div>
        <button type="button" onClick={onTable} className="ml-auto text-sm font-bold text-orange-fonce hover:underline">
          {t('fm.squadBoard.table')} →
        </button>
      </div>

      <div className="grid xl:grid-cols-[minmax(0,1.6fr)_minmax(19rem,1fr)]">
        <div className="min-w-0 overflow-x-auto py-2 xl:border-r xl:border-canard/20 xl:pr-5">
          <table className="w-full whitespace-nowrap text-[0.95rem]">
            <thead>
              <tr className="feuille-label border-b border-canard text-left">
                <th className="w-10 py-1.5 font-normal">{t('fm.squadBoard.col.num')}</th>
                <th className="py-1.5 font-normal">{t('fm.squadBoard.col.player')}</th>
                <th className="px-2 py-1.5 font-normal">{t('fm.squadBoard.col.pos')}</th>
                <th className="px-2 py-1.5 text-right font-normal">{t('fm.squadBoard.col.age')}</th>
                <th className="px-2 py-1.5 text-right font-normal">{t('fm.squadBoard.col.apps')}</th>
                <th className="px-2 py-1.5 text-right font-normal">{t('fm.squadBoard.col.goals')}</th>
                <th className="px-2 py-1.5 text-right font-normal">{t('fm.squadBoard.col.avg')}</th>
                <th className="px-2 py-1.5 text-right font-normal">{t('fm.squadBoard.col.condition')}</th>
                <th className="px-2 py-1.5 font-normal">{t('fm.squadBoard.col.form')}</th>
                <th className="py-1.5 text-right font-normal">{t('fm.squadBoard.col.last')}</th>
              </tr>
            </thead>
            <tbody>
              {list.map((p) => {
                const l5 = last(p);
                const lastRating = l5.at(-1) ?? null;
                const on = sel?.id === p.id;
                return (
                  <tr
                    key={p.id}
                    onClick={() => setPicked(p.id)}
                    className={`cursor-pointer border-b border-canard/10 ${on ? 'bg-[#FFE7BC]' : 'hover:bg-canard/[0.04]'}`}
                  >
                    <td className="py-1.5 font-bold tabular-nums">{numbers.get(p.id) ?? '–'}</td>
                    <td className="py-1.5 font-semibold">
                      {p.name}
                      {p.injury && <span className="ml-1.5 text-xs font-bold text-corail" title={p.injury}>✚</span>}
                    </td>
                    <td className="px-2 py-1.5 font-mono text-[0.8rem] text-brun">{p.positions[0] ? POS_LABEL[p.positions[0]] : '–'}</td>
                    <td className="px-2 py-1.5 text-right tabular-nums text-brun">{p.age ?? '–'}</td>
                    <td className="px-2 py-1.5 text-right tabular-nums">{p.apps ?? '–'}</td>
                    <td className="px-2 py-1.5 text-right tabular-nums">{p.goals ?? '–'}</td>
                    <td className="px-2 py-1.5 text-right tabular-nums">{p.avgRating ? nf2.format(p.avgRating) : '–'}</td>
                    <td className={`px-2 py-1.5 text-right tabular-nums ${p.condition != null && p.condition < 85 ? 'font-bold text-corail' : ''}`}>{p.condition != null ? Math.round(p.condition) : '–'}</td>
                    <td className="px-2 py-1.5">
                      <span className="flex gap-0.5" title={l5.map((r) => nf2.format(r)).join(' · ')}>
                        {Array.from({ length: 5 }, (_, k) => {
                          const r = l5[l5.length - 5 + k];
                          return <span key={k} className={`h-3 w-3 ${r == null ? 'border border-canard/25' : tone(r)}`} />;
                        })}
                      </span>
                    </td>
                    <td className="py-1.5 text-right font-semibold tabular-nums">{lastRating != null ? nf2.format(lastRating) : '–'}</td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>

        {sel && (
          <aside className="min-w-0 py-3 xl:pl-5">
            <div className="flex gap-4">
              <button type="button" onClick={() => openSheet?.(sel.id)} className="shrink-0 ring-1 ring-canard/20" title={t('fm.squadBoard.sheet')}>
                <Face id={sel.id} name={sel.name} size={96} className="!rounded-none" />
              </button>
              <div className="min-w-0">
                <h3 className="text-2xl font-bold leading-tight">{sel.name}</h3>
                <p className="text-brun">
                  {[sel.positionsLabel || (sel.positions[0] ? POS_LABEL[sel.positions[0]] : null), sel.age != null ? t('fm.squadBoard.age', { count: sel.age }) : null].filter(Boolean).join(' · ')}
                </p>
                <p className="mt-1.5 flex gap-4 tabular-nums">
                  {[
                    [sel.apps ?? 0, t('fm.squadBoard.apps')],
                    [sel.goals ?? 0, t('fm.squadBoard.goals')],
                    [sel.avgRating ? nf2.format(sel.avgRating) : '–', t('fm.squadBoard.avg')],
                  ].map(([v, l]) => (
                    <span key={String(l)}>
                      <b className="text-lg">{v}</b> <span className="text-sm text-brun">{l}</span>
                    </span>
                  ))}
                </p>
              </div>
            </div>
            <p className="feuille-label mt-4 border-b border-canard/30 pb-1">{t('fm.squadBoard.lastRatings')}</p>
            {selLast.length ? (
              <div className="mt-2 flex h-20 items-end gap-2">
                {selLast.map((r, k) => (
                  <div key={k} className="flex flex-1 flex-col items-center justify-end">
                    <span className="mb-0.5 text-xs tabular-nums">{nf2.format(r)}</span>
                    <span className={`w-full ${tone(r)}`} style={{ height: `${Math.max(6, ((Math.min(9, r) - 5) / 4) * 56)}px` }} />
                  </div>
                ))}
              </div>
            ) : (
              <p className="mt-1 text-sm text-brun">{t('fm.squadBoard.noRatings')}</p>
            )}
            <dl className="mt-4 grid grid-cols-2 border-t border-canard/30 sm:grid-cols-3">
              {details(sel).map(([k, v, warn]) => (
                <div key={k} className="border-b border-canard/10 py-1.5 pr-2">
                  <dt className="feuille-label truncate">{t(`fm.squadBoard.stat.${k}`)}</dt>
                  <dd className={`truncate font-semibold ${warn ? 'text-corail' : ''}`} title={String(v)}>
                    {v}
                  </dd>
                </div>
              ))}
            </dl>
            <SeasonBlock player={sel} season={seasonStats} />
            {(sel.injury || sel.suspension) && <p className="mt-3 border-l-2 border-corail pl-2 text-sm font-semibold text-corail">✚ {sel.injury ?? sel.suspension}</p>}
            <div className="mt-4 flex gap-2">
              <button type="button" onClick={() => openSheet?.(sel.id)} className="feuille-btn plein">
                {t('fm.squadBoard.sheet')}
              </button>
              <button type="button" onClick={onCompare} className="feuille-btn">
                {t('fm.squadBoard.compare')}
              </button>
            </div>
          </aside>
        )}
      </div>
    </section>
  );
}

type Season = { at: string; board: ReturnType<typeof statsBoard> } | null;

const fmtStat = (k: StatKey, v: number, lang: string | undefined) =>
  k.endsWith('Pct') ? `${Math.round(v)} %` : new Intl.NumberFormat(lang, { maximumFractionDigits: k === 'mistakes' ? 0 : k === 'distance90' ? 1 : 2 }).format(v);

/** En match cette saison : minutes et mesures de sa ligne, avec son rang parmi les joueurs de la ligne (barre). */
function SeasonBlock({ player, season }: { player: FmPlayer; season: Season }) {
  const { t, i18n } = useTranslation();
  const date = new Intl.DateTimeFormat(i18n.resolvedLanguage, { day: 'numeric', month: 'long' });
  const r = season?.board.players.find((x) => x.player.id === player.id);
  const metrics = STAT_METRICS.filter((m) => player.line && m.lines.includes(player.line) && r?.stats[m.key] != null);
  return (
    <div className="mt-5">
      <div className="flex items-baseline justify-between gap-2 border-b border-canard/30 pb-1">
        <p className="feuille-label">{t('fm.squadBoard.season.title')}</p>
        {r && <p className="text-sm text-brun">{t('fm.squadBoard.season.minutes', { count: Math.round(r.minutes) })}</p>}
      </div>
      {!r || !metrics.length ? (
        <p className="mt-1 text-sm text-brun">{t('fm.squadBoard.season.none')}</p>
      ) : (
        <>
          <ul className="mt-2 space-y-1.5">
            {metrics.map((m) => {
              const mark = r.marks[m.key];
              return (
                <li key={m.key} className="grid grid-cols-[minmax(0,1fr)_4.5rem_5rem] items-center gap-2 text-sm">
                  <span className="truncate ">{t(`fm.stats.col.${m.key}`)}</span>
                  <span className="text-right font-semibold tabular-nums">{fmtStat(m.key, r.stats[m.key]!, i18n.resolvedLanguage)}</span>
                  <span className="h-1.5 overflow-hidden bg-canard/10" title={mark ? t('fm.squadBoard.season.rank') : undefined}>
                    {mark && <span className={`block h-full ${mark.rank >= 0.67 ? 'bg-eau-fonce' : mark.rank >= 0.34 ? 'bg-orange' : 'bg-corail'}`} style={{ width: `${Math.max(8, mark.rank * 100)}%` }} />}
                  </span>
                </li>
              );
            })}
          </ul>
          <p className="mt-2 text-xs text-brun">
            {r.enough ? t('fm.squadBoard.season.legend') : t('fm.squadBoard.season.few')}
            {season?.at ? ` ${t('fm.squadBoard.season.at', { date: date.format(new Date(season.at)) })}` : ''}
          </p>
        </>
      )}
    </div>
  );
}
