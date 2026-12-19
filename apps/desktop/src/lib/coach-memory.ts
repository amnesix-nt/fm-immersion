import { memoryFollowUps, starterMemoryKey, type CoachMemory, type FmPlayer, type MemoryChoice, type MemoryFollowUp, type StarterAdvice } from '@fm-immersion/module-fm';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import type { TFunction } from 'i18next';
import { useEffect, useMemo } from 'react';
import { fmData } from './data';

/**
 * Mémoire du « pourquoi » côté appli : les décisions du coach sur les conseils de l'adjoint sont gardées dans la base
 * locale, par carrière, avec la date du jeu et les chiffres du moment. L'adjoint y revient plus tard dans la Feuille du
 * jour, et donc dans la marge en jeu (voir `modules/fm/src/coach-memory.ts`).
 */
const keyOf = (saveId: string) => ['fm', 'coach-memory', saveId] as const;

export function useCoachMemory(saveId: string, players: FmPlayer[], gameDate: string) {
  const qc = useQueryClient();
  const { data } = useQuery({ queryKey: keyOf(saveId), queryFn: () => fmData.coachMemory(saveId), enabled: !!saveId });
  const rows = useMemo(() => data ?? [], [data]);
  const { shown, toMark } = useMemo(() => memoryFollowUps(rows as CoachMemory[], players, gameDate), [rows, players, gameDate]);

  // Une conclusion n'est tirée qu'une fois : on note sa date du jeu et son issue.
  const markSig = toMark.map((m) => `${m.key}:${m.outcome}`).join(',');
  useEffect(() => {
    if (!saveId || !toMark.length) return;
    void Promise.all(toMark.map((m) => fmData.markDecisionReviewed(saveId, m.key, gameDate.slice(0, 10), m.outcome)))
      .then(() => qc.invalidateQueries({ queryKey: keyOf(saveId) }))
      .catch(() => undefined);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [markSig, saveId]);

  /** « Je change » ou « Je garde » sur un changement de titulaire proposé ; `null` : le coach annule sa décision. */
  const decideStarter = (a: StarterAdvice, pos: string, choice: MemoryChoice | null) => {
    if (!saveId) return;
    const context = {
      pos,
      starterId: a.starter.id,
      starterName: a.starter.name,
      betterId: a.better.id,
      betterName: a.better.name,
      starterFit: a.starterFit,
      betterFit: a.betterFit,
      starterApps: a.starter.apps,
      betterApps: a.better.apps,
    };
    const key = starterMemoryKey(context, gameDate);
    const job = choice ? fmData.rememberDecision({ saveId, key, kind: 'starter', choice, gameDate: gameDate.slice(0, 10), context }) : fmData.forgetDecision(saveId, key);
    void job.then(() => qc.invalidateQueries({ queryKey: keyOf(saveId) })).catch(() => undefined);
  };

  return { followUps: shown, decideStarter };
}

/** La phrase de l'adjoint qui revient sur une décision, dans la langue du joueur. */
export function followUpText(t: TFunction, f: MemoryFollowUp, lang: string): string {
  const date = new Intl.DateTimeFormat(lang, { day: 'numeric', month: 'long', timeZone: 'UTC' }).format(new Date(`${f.decidedOn}T00:00:00Z`));
  const rating = new Intl.NumberFormat(lang, { minimumFractionDigits: 2, maximumFractionDigits: 2 }).format(f.rating);
  return t(`sheet.memory.${f.outcome}`, { date, starter: f.starter, better: f.better, count: f.games, rating });
}
