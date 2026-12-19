import {
  POS_LABEL,
  identityCheck,
  projectCompat,
  rankTargets,
  type FmPlayer,
  type IdentityRule,
  type Project,
  type StoredTarget,
  type TacticEngine,
} from '@fm-immersion/module-fm';
import type { TFunction } from 'i18next';

/**
 * « Rentre-t-il chez nous ? » pour l'écran Recrutement de FM27 (plugin 0.14.0) : chaque joueur suivi, jugé comme dans
 * Mercato › Cibles : ce qu'il apporte au onze du projet (titulaire, doublure, rien), sa note de projet (fait pour notre
 * jeu ?), ce qu'il respecte de l'identité du club voulue par la direction, et son prix face au budget.
 * Tout est rédigé ici ; le plugin affiche.
 */
export interface RecruitLine {
  id: string;
  name: string;
  /** Âge et club. */
  sub: string;
  pos: string;
  tone: 'good' | 'info' | 'warn' | 'bad';
  /** « Titulaire », « Doublure », « N'apporte rien », « À juger ». */
  verdict: string;
  /** La phrase de l'adjoint. */
  line: string;
  /** Lettre de la note de projet (A à E), vide si on ne sait pas. */
  grade: string;
  /** Détail de la note, en une ligne. */
  parts: string;
  identity: IdentityRule[];
  price: string;
  priceTone: 'info' | 'bad';
}

export interface RecruitInput {
  engine: TacticEngine;
  project: Project;
  targets: StoredTarget[];
  squad: FmPlayer[];
  /** Lignes de la culture du club (`clubIdentity`). */
  culture: string[];
  /** Nationalités vues dans l'effectif, telles que le jeu les écrit (pour reconnaître une ligne de nationalité). */
  known?: string[];
  /** Budget de transfert restant, s'il est connu. */
  budget: number | null;
  lang?: string;
}

export const MAX_RECRUITS = 14;

export function recruitLines(t: TFunction, input: RecruitInput): RecruitLine[] {
  const { engine, project, squad, culture, budget, lang } = input;
  const n1 = new Intl.NumberFormat(lang, { minimumFractionDigits: 1, maximumFractionDigits: 1 });
  const signed = (v: number) => `${v >= 0 ? '+' : '−'}${n1.format(Math.abs(v))}`;
  const money = new Intl.NumberFormat(lang, { notation: 'compact', maximumFractionDigits: 1 });
  const known = [...(input.known ?? []), ...input.targets.flatMap((p) => (p.nationality ? [p.nationality] : []))];
  const live = input.targets.filter((p) => !p.dismissed);
  const judged = live.filter((p) => Object.keys(p.attributes).length);
  const unknown = live.filter((p) => !Object.keys(p.attributes).length);
  const rows = [...rankTargets(engine, judged, project, squad), ...unknown.map((target) => ({ target, best: null }))].slice(0, MAX_RECRUITS);
  return rows.map(({ target, best }) => {
    const p = target as StoredTarget;
    const hasAttrs = Object.keys(p.attributes).length > 0;
    const compat = hasAttrs ? projectCompat(engine, project, p) : null;
    const pos = best ? POS_LABEL[best.slot.pos] : (p.positions[0] ? POS_LABEL[p.positions[0]] : '');
    const fit = best ? n1.format(best.fit) : '';
    let tone: RecruitLine['tone'] = 'info';
    let verdict = t('ingameToday.recruit.verdict.unknown');
    let line = t('ingameToday.recruit.line.unknown');
    if (best?.verdict === 'starter') {
      tone = 'good';
      verdict = t('ingameToday.recruit.verdict.starter');
      line = best.over ? t('ingameToday.recruit.line.starter', { pos, fit, gain: signed(best.gain), over: best.over.name }) : t('ingameToday.recruit.line.starterFree', { pos, fit });
    } else if (best?.verdict === 'backup') {
      tone = 'info';
      verdict = t('ingameToday.recruit.verdict.backup');
      line = best.over ? t('ingameToday.recruit.line.backup', { pos, fit, over: best.over.name }) : t('ingameToday.recruit.line.backupFree', { pos, fit });
    } else if (best) {
      tone = 'warn';
      verdict = t('ingameToday.recruit.verdict.none');
      line = best.over ? t('ingameToday.recruit.line.none', { pos, fit, gain: signed(best.gain), over: best.over.name }) : t('ingameToday.recruit.line.noneFree', { pos, fit });
    } else if (hasAttrs) {
      tone = 'bad';
      verdict = t('ingameToday.recruit.verdict.none');
      line = t('ingameToday.recruit.line.noPosition');
    }
    const g = compat && !compat.noPosition ? compat.grade : null;
    const value = typeof p.value === 'number' && p.value > 0 ? p.value : null;
    const over = value != null && budget != null && value > budget;
    return {
      id: String(p.id),
      name: p.name,
      sub: [typeof p.age === 'number' ? t('ingameToday.scout.age', { n: p.age }) : '', p.club ?? t('ingameToday.scout.noClub')].filter(Boolean).join(' · '),
      pos,
      tone,
      verdict,
      line,
      grade: g?.letter ?? '',
      parts: g ? g.parts.map((x) => `${t(`fm.grade.${x.id}`)} ${x.score}`).join(' · ') : '',
      identity: identityCheck(culture, { age: p.age, nationality: p.nationality }, known),
      price: value != null ? (over ? t('ingameToday.recruit.overBudget', { v: money.format(value) }) : money.format(value)) : '',
      priceTone: over ? 'bad' : 'info',
    };
  });
}
