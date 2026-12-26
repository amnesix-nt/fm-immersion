import {
  setPiecePlan,
  setPieceTakers,
  SP_ATTACK_GROUPS,
  SP_DEFENCE_GROUPS,
  type FmPlayer,
  type GameSlot,
  type SpArea,
  type SpGroup,
  type SpRanked,
} from "@fm-immersion/module-fm";
import { useMemo } from "react";
import { useTranslation } from "react-i18next";
import { useTacticChoice } from "./FmTactic";
import { Panel, PlayerLink, Tag } from "./FmUi";

/**
 * Coups de pied arrêtés : tireurs, joueurs de chaque groupe de FM27 et combinaisons conseillées, à partir du onze de la
 * tactique du moment (le même que Composition). Consultatif : le joueur règle lui-même dans le jeu.
 */
export function FmSetPieces({
  players,
  folder,
  gameFormation,
  gameTactic = null,
  lineup,
}: {
  players: FmPlayer[];
  folder: string;
  gameFormation: string | null;
  gameTactic?: string | null;
  lineup: GameSlot[] | null;
}) {
  const { t } = useTranslation();
  const { plan } = useTacticChoice(
    players,
    folder,
    gameFormation,
    lineup,
    gameTactic,
  );
  const xi = useMemo(() => {
    const fromPlan = plan
      ? plan.slots.flatMap((sl) => (sl.player ? [sl.player] : []))
      : [];
    return fromPlan.length ? fromPlan : players.filter((p) => !p.injury);
  }, [plan, players]);
  const sp = useMemo(() => setPiecePlan(xi), [xi]);
  const captain = useMemo(
    () => setPieceTakers(xi).find((k) => k.role === "captain") ?? null,
    [xi],
  );
  const nf1 = (v: number) =>
    v.toLocaleString(undefined, {
      minimumFractionDigits: 1,
      maximumFractionDigits: 1,
    });

  const card = (title: string, list: SpRanked[], extra?: string) => (
    <div key={title} className="rounded-lg bg-canard/5 p-3">
      <p className="text-xs font-bold uppercase tracking-wide text-canard/60">
        {title}
      </p>
      {extra && <p className="mt-0.5 text-xs text-brun">{extra}</p>}
      {list.length ? (
        <ol className="mt-1 space-y-0.5">
          {list.map((r, i) => (
            <li
              key={r.player.id}
              className={`flex items-center justify-between gap-2 ${i ? "text-sm text-brun" : "font-bold"}`}
            >
              <span className="min-w-0 truncate">
                {i + 1}.{" "}
                <PlayerLink
                  player={r.player}
                  className={i ? "" : "font-bold"}
                  face={i === 0}
                />
              </span>
              <span className="tabular-nums">{nf1(r.score)}</span>
            </li>
          ))}
        </ol>
      ) : (
        <p className="mt-1 text-sm text-brun">{t("fm.takers.none")}</p>
      )}
    </div>
  );

  const groupCards = (groups: SpGroup[]) =>
    groups.map((g) =>
      card(t(`fm.sp.group.${g}`), sp.groups[g], t(`fm.sp.groupHelp.${g}`)),
    );
  const areas: SpArea[] = [
    "attCorner",
    "defCorner",
    "directFk",
    "wideFk",
    "throwIn",
    "team",
  ];

  return (
    <div className="space-y-5">
      <p className="text-sm text-brun">{t("fm.sp.intro")}</p>

      <Panel title={t("fm.sp.takersTitle")}>
        <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
          {captain &&
            card(
              t("fm.takers.role.captain"),
              [captain.first, captain.second].filter((x): x is SpRanked => !!x),
            )}
          {card(t("fm.takers.role.penalties"), sp.takers.penalties)}
          {card(t("fm.sp.task.directFreeKicks"), sp.takers.directFreeKicks)}
          {card(t("fm.sp.task.wideFreeKicks"), sp.takers.wideFreeKicks)}
          {(["left", "right"] as const).map((side) => {
            const c = sp.corners[side];
            const list = c
              ? sp.takers[
                  `corner${side === "left" ? "Left" : "Right"}${c.swing === "in" ? "In" : "Out"}`
                ]
              : [];
            return card(
              t(`fm.sp.corner.${side}`),
              list,
              c ? t(`fm.sp.swing.${c.swing}`) : undefined,
            );
          })}
          {card(t("fm.takers.role.longThrows"), sp.takers.longThrows)}
        </div>
      </Panel>

      <Panel title={t("fm.sp.attackTitle")}>
        <p className="mb-2 text-sm text-brun">{t("fm.sp.groupsHelp")}</p>
        <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
          {groupCards(SP_ATTACK_GROUPS)}
        </div>
      </Panel>

      <Panel title={t("fm.sp.defenceTitle")}>
        <div className="grid gap-2 sm:grid-cols-2 lg:grid-cols-4">
          {groupCards(SP_DEFENCE_GROUPS)}
        </div>
      </Panel>

      <Panel
        title={t("fm.sp.adviceTitle")}
        action={<Tag tone="info">{t("fm.sp.toTest")}</Tag>}
      >
        <div className="space-y-3">
          {areas.map((area) => {
            const items = sp.advice.filter((a) => a.area === area);
            if (!items.length) return null;
            return (
              <div key={area}>
                <p className="text-xs font-bold uppercase tracking-wide text-canard/60">
                  {t(`fm.sp.area.${area}`)}
                </p>
                <ul className="mt-1 list-disc space-y-0.5 pl-5 text-sm">
                  {items.map((a) => (
                    <li key={a.key}>
                      {t(`fm.sp.advice.${area}.${a.key}`, a.params)}
                    </li>
                  ))}
                </ul>
              </div>
            );
          })}
        </div>
        <p className="mt-3 text-xs text-brun">{t("fm.sp.where")}</p>
      </Panel>
    </div>
  );
}
