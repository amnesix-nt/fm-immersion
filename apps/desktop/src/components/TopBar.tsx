import { useQuery } from '@tanstack/react-query';
import { useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { Link, NavLink, useLocation } from 'react-router-dom';
import logoMaillot from '../assets/logo-maillot.svg';
import { shownGameDate, useCareer, useCareerStore } from '../lib/career';
import { pageOf, PARTS } from '../lib/club-nav';
import { fmData } from '../lib/data';
import { useUi } from '../lib/ui-store';
import { Crest } from './Crest';
import { CareerCard } from './Sidebar';

/*
 * Menu du haut, thème « Feuille de match » (12/12/2026) : un seul niveau de menu.
 * Rangée 1 = la Feuille du jour (l'écran d'ouverture), les quatre dossiers (Effectif, Tactique, Mercato, Journal) et, à
 * droite, la recherche, les réglages et le coach.
 * Rangée 2 = la ligne d'état de la partie (club, date de jeu, actions de lecture posées par la carrière, voir
 * `TOPBAR_ACTIONS`) et, pour un dossier qui en a, ses pages.
 */

/** Emplacement, dans la rangée 2, des actions de la carrière (état du jeu, dernière lecture, « Actualiser »). */
export const TOPBAR_ACTIONS = 'fmi-topbar-actions';

type Section = 'sheet' | 'squad' | 'tactic' | 'mercato' | 'journal' | 'game';
interface Sub {
  to: string;
  label: string;
}

/** Dossier ouvert d'après l'adresse. Les résultats sont rangés avec la tactique (ce que les matchs disent du jeu). */
export function sectionOf(pathname: string): Section {
  if (pathname.startsWith('/club/')) {
    const p = pageOf(pathname.slice('/club/'.length));
    return p === 'squad' ? 'squad' : p === 'mercato' ? 'mercato' : p === 'home' ? 'sheet' : 'tactic';
  }
  if (/^\/(gazette|presse|fil|discord|photos|carriere|vie|defis|monde)/.test(pathname)) return 'journal';
  if (/^\/(visages|sauvegardes|reglages|parties|nouveautes)/.test(pathname)) return 'game';
  return 'sheet';
}

export function TopBar() {
  const { t, i18n } = useTranslation();
  const { pathname } = useLocation();
  const { saveId } = useCareer();
  const todo = useCareerStore((s) => s.todo);
  const now = useCareerStore((s) => s.sync.now);
  const setSearch = useUi((s) => s.setSearchOpen);
  const { data: snapshot } = useQuery({ queryKey: ['fm', saveId, 'latest'], queryFn: () => fmData.latest(saveId), enabled: !!saveId });
  const { data: settings } = useQuery({ queryKey: ['fm', saveId, 'settings'], queryFn: () => fmData.settings(saveId), enabled: !!saveId });
  const section = sectionOf(pathname);
  const todoViews = saveId && todo.at.startsWith(`${saveId}|`) ? todo.views : [];
  const count = (page: string) => todoViews.filter((v) => pageOf(v) === page).length;

  const SECTIONS: { id: Section; to: string; label: string; badge?: number }[] = [
    { id: 'sheet', to: '/', label: t('topbar.sheet') },
    { id: 'squad', to: '/club/squad', label: t('layout.navShort.squad'), badge: count('squad') },
    { id: 'tactic', to: '/club/tactic', label: t('layout.navShort.tactic'), badge: count('tactic') },
    { id: 'mercato', to: '/club/mercato', label: t('layout.navShort.mercato'), badge: count('mercato') },
    { id: 'journal', to: '/gazette', label: t('topbar.journal') },
  ];
  const SUBS: Partial<Record<Section, Sub[]>> = {
    tactic: [
      { to: '/club/tactic', label: t('layout.navShort.tactic') },
      { to: '/club/results', label: t('fm.tabNames.results') },
    ],
    journal: [
      { to: '/gazette', label: t('layout.navShort.gazette') },
      { to: '/presse', label: t('layout.navShort.press') },
      { to: '/fil', label: t('layout.navShort.feed') },
      { to: '/discord', label: t('layout.navShort.discord') },
      { to: '/photos', label: t('layout.nav.photos') },
      { to: '/carriere', label: t('careerPage.title') },
      { to: '/vie', label: t('myLife.title') },
      { to: '/defis', label: t('modes.challenges.title') },
      { to: '/monde', label: t('modes.world.title') },
    ],
    game: [
      { to: '/visages', label: t('layout.nav.faces') },
      { to: '/sauvegardes', label: t('layout.nav.saves') },
      { to: '/reglages', label: t('layout.nav.settings') },
      { to: '/nouveautes', label: t('whatsNew.pageTitle') },
    ],
  };
  const subs = SUBS[section] ?? [];
  // Page active : l'adresse commence par son lien (les parties d'un écran du club restent sur leur écran).
  const subActive = (to: string) => {
    if (to.startsWith('/club/')) return pathname.startsWith('/club/') && pageOf(pathname.slice(6)) === pageOf(to.slice(6));
    return pathname === to || pathname.startsWith(`${to}/`);
  };
  const gameDate = shownGameDate(snapshot, now);
  const dateFmt = new Intl.DateTimeFormat(i18n.resolvedLanguage, { weekday: 'short', day: '2-digit', month: '2-digit', year: 'numeric' });

  return (
    <header className="sticky top-0 z-50 bg-[#F5F2EA] text-canard">
      {/* Rangée 1 : logo, feuille du jour et dossiers, outils */}
      <div className="flex h-12 items-stretch border-b-[3px] border-double border-canard px-4 xl:px-7">
        <Link to="/" className="flex shrink-0 items-center gap-2.5 border-r border-canard/20 pr-5" aria-label="FM Immersion">
          <img src={logoMaillot} alt="" className="h-7 w-7" />
          <span className="text-[0.95rem] font-bold tracking-[0.08em]">FM IMMERSION</span>
        </Link>
        <nav className="flex min-w-0 flex-1 items-stretch overflow-x-auto" aria-label={t('nav.modes')}>
          {SECTIONS.map((s) => (
            <Link
              key={s.id}
              to={s.to}
              className={`flex items-center gap-1.5 whitespace-nowrap border-r border-canard/20 px-5 text-[0.975rem] ${section === s.id ? 'font-bold text-canard' : 'font-medium text-brun hover:text-canard'}`}
              aria-current={section === s.id ? 'page' : undefined}
            >
              <span className={section === s.id ? 'feuille-hl' : undefined}>{s.label}</span>
              {!!s.badge && <span className="bg-canard px-1 font-mono text-[0.65rem] leading-4 text-white">{s.badge}</span>}
            </Link>
          ))}
        </nav>
        <div className="flex items-center gap-3 pl-3">
          <button type="button" onClick={() => setSearch(true)} className="hidden w-72 items-center justify-between border border-canard bg-white px-2.5 py-1 text-sm text-brun hover:text-canard md:flex">
            {t('search.placeholder')} <kbd className="font-mono text-xs">Ctrl K</kbd>
          </button>
          <Link
            to="/reglages"
            className={`flex h-8 w-8 items-center justify-center ${section === 'game' ? 'bg-canard text-white' : 'text-canard hover:bg-canard/5'}`}
            title={t('layout.groups.game')}
            aria-label={t('layout.groups.game')}
          >
            <svg viewBox="0 0 24 24" className="h-5 w-5 fill-none stroke-current" strokeWidth={2} strokeLinecap="round" strokeLinejoin="round" aria-hidden>
              <circle cx="12" cy="12" r="3" />
              <path d="M19.4 15a1.7 1.7 0 00.3 1.8l.1.1a2 2 0 11-2.8 2.8l-.1-.1a1.7 1.7 0 00-1.8-.3 1.7 1.7 0 00-1 1.5V21a2 2 0 11-4 0v-.1a1.7 1.7 0 00-1.1-1.5 1.7 1.7 0 00-1.8.3l-.1.1a2 2 0 11-2.8-2.8l.1-.1a1.7 1.7 0 00.3-1.8 1.7 1.7 0 00-1.5-1H3a2 2 0 110-4h.1a1.7 1.7 0 001.5-1.1 1.7 1.7 0 00-.3-1.8l-.1-.1a2 2 0 112.8-2.8l.1.1a1.7 1.7 0 001.8.3H9a1.7 1.7 0 001-1.5V3a2 2 0 114 0v.1a1.7 1.7 0 001 1.5 1.7 1.7 0 001.8-.3l.1-.1a2 2 0 112.8 2.8l-.1.1a1.7 1.7 0 00-.3 1.8V9a1.7 1.7 0 001.5 1H21a2 2 0 110 4h-.1a1.7 1.7 0 00-1.5 1z" />
            </svg>
          </Link>
          <CoachMenu photo={settings?.coachPhoto ?? null} />
        </div>
      </div>

      {/* Rangée 2 : la ligne d'état de la partie, les pages du dossier, les actions de lecture */}
      <div className="flex min-h-10 flex-wrap items-center gap-x-5 gap-y-1 border-b border-canard px-4 py-1 text-sm xl:px-7">
        {snapshot ? (
          <span className="flex items-center gap-2">
            <Crest club={snapshot.club} size={22} />
            <span className="text-base font-bold">{snapshot.club}</span>
          </span>
        ) : (
          <span className="text-brun">{t('layout.career.noData')}</span>
        )}
        {gameDate && <span className="font-mono text-[0.9rem] first-letter:uppercase">{dateFmt.format(new Date(gameDate))}</span>}
        {subs.length > 0 && (
          <nav className="flex items-center border-l border-canard/20 pl-3" aria-label={t('topbar.screens')}>
            {subs.map((s) => (
              <NavLink key={s.to} to={s.to} className={() => `px-2.5 py-0.5 ${subActive(s.to) ? 'bg-canard font-bold text-white' : 'font-medium text-brun hover:text-canard'}`}>
                {s.label}
              </NavLink>
            ))}
          </nav>
        )}
        <div id={TOPBAR_ACTIONS} className="ml-auto flex items-center gap-3" />
      </div>
    </header>
  );
}

/** Le coach en haut à droite : sa photo ; au clic, la carte de la carrière (photo, club, choix de la partie), la langue et la version. */
function CoachMenu({ photo }: { photo: string | null }) {
  const { t, i18n } = useTranslation();
  const [open, setOpen] = useState(false);
  const box = useRef<HTMLDivElement>(null);
  const otherLang = i18n.resolvedLanguage === 'fr' ? 'en' : 'fr';
  useEffect(() => {
    if (!open) return;
    const close = (e: MouseEvent | KeyboardEvent) => {
      if (e instanceof KeyboardEvent ? e.key === 'Escape' : !box.current?.contains(e.target as Node)) setOpen(false);
    };
    document.addEventListener('mousedown', close);
    document.addEventListener('keydown', close);
    return () => {
      document.removeEventListener('mousedown', close);
      document.removeEventListener('keydown', close);
    };
  }, [open]);
  return (
    <div ref={box} className="relative">
      <button type="button" onClick={() => setOpen(!open)} aria-expanded={open} title={t('topbar.coach')} className="flex h-8 w-8 items-center justify-center overflow-hidden rounded-full bg-canard text-white ring-2 ring-orange">
        {photo ? <img src={photo} alt="" className="h-full w-full object-cover" /> : <span className="text-xs font-extrabold">{t('topbar.coachShort')}</span>}
      </button>
      {open && (
        <div className="absolute right-0 top-full z-50 mt-2 w-80 rounded-xl bg-canard p-2 pb-3 shadow-2xl ring-1 ring-white/15">
          <CareerCard />
          <div className="mt-2 flex items-center justify-between px-3 text-xs font-bold text-white/60">
            <button type="button" className="hover:text-white" onClick={() => i18n.changeLanguage(otherLang)}>
              {t('nav.language')}
            </button>
            <Link to="/nouveautes" className="hover:text-white" onClick={() => setOpen(false)}>
              {t('nav.version', { version: __APP_VERSION__ })}
            </Link>
          </div>
        </div>
      )}
    </div>
  );
}
