import {
  fm27PlacementName,
  fm27TrainingRequest,
  fm27WeeksToPlace,
  parseFm27TrainingAnswer,
  type Fm27PlacedWeek,
  type Fm27TrainingAnswer,
} from '@fm-immersion/module-fm';
import { invoke } from '@tauri-apps/api/core';
import { useEffect, useState } from 'react';

// Pose de la semaine d'entraînement dans FM27 par le plugin (0.7.0) : sur clic (écran Entraînement) ou toute seule
// (réglage « poser la semaine toute seule », par carrière). Une demande à la fois, deux minutes au plus chacune.

const AUTO_KEY = 'fmi.training.auto';
const PLACED_KEY = 'fmi.training.placed';
const AUTO_EVENT = 'fmi-training-auto';
const POLL_MS = 3000;
const POLL_TRIES = 40;

/** Semaines déjà posées dans FM27 pour cette carrière, par lundi. */
export function readPlaced(saveId: string): Record<string, Fm27PlacedWeek> {
  try {
    return JSON.parse(localStorage.getItem(`${PLACED_KEY}.${saveId}`) ?? '{}') as Record<string, Fm27PlacedWeek>;
  } catch {
    return {};
  }
}

function savePlaced(saveId: string, monday: string, week: Fm27PlacedWeek) {
  try {
    const all = readPlaced(saveId);
    all[monday] = week;
    // On ne garde que les huit derniers lundis.
    const kept = Object.fromEntries(Object.entries(all).sort(([a], [b]) => b.localeCompare(a)).slice(0, 8));
    localStorage.setItem(`${PLACED_KEY}.${saveId}`, JSON.stringify(kept));
  } catch {
    /* stockage indisponible : la semaine sera reposée */
  }
}

/** Nom du programme pour cette semaine, en tenant compte d'une pose précédente au contenu différent. */
export function placementName(saveId: string, monday: string, days: number[][]): string {
  return fm27PlacementName(monday, days, readPlaced(saveId)[monday]);
}

/** Réglage « poser la semaine toute seule » de la carrière (coupé par défaut). */
export function useAutoTraining(saveId: string): [boolean, (on: boolean) => void] {
  const read = () => !!saveId && localStorage.getItem(`${AUTO_KEY}.${saveId}`) === '1';
  const [on, setOn] = useState(read);
  useEffect(() => {
    setOn(read());
    const sync = () => setOn(read());
    window.addEventListener(AUTO_EVENT, sync);
    return () => window.removeEventListener(AUTO_EVENT, sync);
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [saveId]);
  const set = (v: boolean) => {
    try {
      localStorage.setItem(`${AUTO_KEY}.${saveId}`, v ? '1' : '0');
    } catch {
      /* stockage indisponible */
    }
    window.dispatchEvent(new Event(AUTO_EVENT));
  };
  return [on, set];
}

let busy = false;

/**
 * Écrit le programme dans `schedules`, demande au plugin de le poser et suit son compte rendu. La demande est toujours
 * retirée à la fin (posée, refusée ou sans réponse) : rien n'est posé plus tard sans que le joueur le sache.
 * null : pas de réponse du plugin (jeu fermé, plugin plus ancien) ou une autre pose en cours.
 */
export async function placeWeek(o: {
  saveId: string;
  folder: string;
  monday: string;
  days: number[][];
  description: string;
  onUpdate?: (a: Fm27TrainingAnswer) => void;
}): Promise<Fm27TrainingAnswer | null> {
  if (busy) return null;
  busy = true;
  let name = placementName(o.saveId, o.monday, o.days);
  try {
    const path = await invoke<string>('fm_write_schedule', { folder: o.folder, name, description: o.description, days: o.days });
    // Le plugin cherche le fichier sous ce nom : on reprend celui réellement écrit (caractères interdits retirés).
    name = path.split(/[\\/]/).pop()?.replace(/\.fmf$/i, '') || name;
    const json = fm27TrainingRequest(o.monday, new Date().toISOString(), name);
    const key = (JSON.parse(json) as { key: string }).key;
    await invoke('fm_write_training', { folder: o.folder, json });
    for (let i = 0; i < POLL_TRIES; i++) {
      await new Promise((r) => setTimeout(r, POLL_MS));
      const raw = await invoke<string | null>('fm_read_training_answer', { folder: o.folder }).catch(() => null);
      const a = raw ? parseFm27TrainingAnswer(raw, key) : null;
      if (!a) continue;
      o.onUpdate?.(a);
      if (a.status === 'pending') continue;
      if (a.status === 'ok') savePlaced(o.saveId, o.monday, { days: JSON.stringify(o.days), name });
      return a;
    }
    return null;
  } finally {
    await invoke('fm_write_training', { folder: o.folder, json: null }).catch(() => undefined);
    busy = false;
  }
}

// Une tentative par carrière, date de jeu et contenu de semaine : un refus ne fait pas boucler.
const tried = new Set<string>();

/** Pose dans l'ordre les semaines pas encore dans FM27 (ou changées) ; s'arrête au premier échec. */
export async function placeMissingWeeks(o: { saveId: string; folder: string; gameDate: string; weeks: { monday: string; days: number[][] }[]; description: string }) {
  for (const w of fm27WeeksToPlace(o.weeks, readPlaced(o.saveId))) {
    const k = `${o.saveId}|${o.gameDate}|${w.monday}|${JSON.stringify(w.days)}`;
    if (tried.has(k) || busy) return;
    tried.add(k);
    const a = await placeWeek({ saveId: o.saveId, folder: o.folder, monday: w.monday, days: w.days, description: o.description });
    if (a?.status !== 'ok') return;
  }
}
