import {
  POS_LABEL,
  attrKey,
  attrOf,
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
  identity: (IdentityRule & { note: string })[];
  price: string;
  priceTone: 'info' | 'bad';
  /** Écran « scène » (plugin 0.14.0) : étiquettes sous le nom (âge, postes, club, nationalité, contrat, connaissance). */
  chips: string[];
  /** Le duel au poste : la cible contre le joueur qui tient le poste, sur les qualités du rôle du projet. */
  duel: { over: string; overId: string; overSub: string; rows: { label: string; a: number; b: number }[]; won: number; lost: number; summary: string } | null;
  /** Sa place dans le onze du projet : les onze postes (en %, x de gauche à droite, y du but adverse au sien) et le sien. */
  pitch: { slots: { x: number; y: number }[]; at: number; label: string } | null;
  /** L'argent : part du budget de transfert (0 à 1, null si inconnue), budget et salaire en clair. */
  money: { share: number | null; budget: string; wage: string };
}

const MAX_DUEL = 12;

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
    // Le duel : contre le titulaire du poste (à défaut la doublure qu'il devancerait), sur les qualités qui pèsent le plus dans le rôle.
    const rival = best ? (best.slot.player ?? best.over) : null;
    let duel: RecruitLine['duel'] = null;
    if (best && rival && rival.id !== p.id) {
      const weights: Record<string, number> = {};
      for (const code of [best.slot.ip, best.slot.oop]) {
        const role = engine.ref.roles.find((r) => r.code === code);
        for (const [k, w] of Object.entries((code === best.slot.oop && role?.weightsOOP) || role?.weights || {})) weights[attrKey(k)] = Math.max(weights[attrKey(k)] ?? 0, w);
      }
      const rowsD = Object.entries(weights)
        .sort((x, y) => y[1] - x[1])
        .flatMap(([k]) => {
          const a = attrOf(p, k);
          const b = attrOf(rival, k);
          return a == null || b == null ? [] : [{ key: k, label: t(`fm.attr.${k}`, { defaultValue: k }), a: Math.round(a), b: Math.round(b) }];
        })
        .slice(0, MAX_DUEL);
      if (rowsD.length >= 4) {
        const won = rowsD.filter((r) => r.a > r.b).length;
        const lost = rowsD.filter((r) => r.a < r.b).length;
        const gap = [...rowsD].sort((x, y) => Math.abs(y.a - y.b) - Math.abs(x.a - x.b))[0]!;
        duel = {
          over: rival.name,
          overId: String(rival.id),
          overSub: best.slot.player ? t('ingameToday.recruit.duel.starter') : t('ingameToday.recruit.duel.backup'),
          rows: rowsD.map(({ label, a, b }) => ({ label, a, b })),
          won,
          lost,
          summary:
            gap.a === gap.b
              ? t('ingameToday.recruit.duel.even', { won, lost })
              : t('ingameToday.recruit.duel.summary', { won, lost, over: rival.name, attr: gap.label, a: gap.a, b: gap.b }),
        };
      }
    }
    const pitch: RecruitLine['pitch'] = best ? { slots: project.slots.map((sl) => ({ x: Math.round(sl.x), y: Math.round(sl.y) })), at: project.slots.indexOf(best.slot), label: pos } : null;
    const nat = p.nationality ?? '';
    const chips = [
      typeof p.age === 'number' ? t('ingameToday.scout.age', { n: p.age }) : '',
      p.positionsLabel || p.positions.map((c) => POS_LABEL[c]).join(', '),
      p.club ?? t('ingameToday.scout.noClub'),
      nat ? nat.charAt(0).toUpperCase() + nat.slice(1) : '',
      p.contractEnd && /^\d{4}/.test(p.contractEnd) ? t('ingameToday.recruit.chip.contract', { year: p.contractEnd.slice(0, 4) }) : '',
      p.scout?.knowledgeText ? t('ingameToday.recruit.chip.knowledge', { text: p.scout.knowledgeText }) : '',
    ].filter(Boolean);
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
      identity: identityCheck(culture, { age: p.age, nationality: p.nationality }, known).map((r) => ({
        ...r,
        note:
          r.kind === 'age' && typeof p.age === 'number'
            ? t('ingameToday.recruit.note.age', { n: p.age })
            : r.kind === 'nationality' && nat
              ? t('ingameToday.recruit.note.nationality', { nat })
              : t('ingameToday.recruit.note.other'),
      })),
      price: value != null ? (over ? t('ingameToday.recruit.overBudget', { v: money.format(value) }) : money.format(value)) : '',
      priceTone: over ? 'bad' : 'info',
      chips,
      duel,
      pitch,
      money: {
        share: value != null && budget != null && budget > 0 ? Math.min(1, value / budget) : null,
        budget: budget != null ? t('ingameToday.recruit.money.budget', { v: money.format(budget) }) : '',
        wage: typeof p.wage === 'number' && p.wage > 0 ? t('ingameToday.recruit.money.wage', { v: money.format(p.wage) }) : '',
      },
    };
  });
}
