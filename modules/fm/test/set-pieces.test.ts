import { describe, expect, it } from "vitest";
import { cornerScore, setPiecePlan, type FmPlayer } from "../src";

const p = (
  id: string,
  pos: string,
  attributes: Record<string, number>,
  foot: string | null = null,
) =>
  ({ id, name: id, positions: [pos], attributes, foot }) as unknown as FmPlayer;

const flat = (v: number) =>
  Object.fromEntries(
    [
      "Corners",
      "Crossing",
      "Technique",
      "FreeKicks",
      "PenaltyTaking",
      "Composure",
      "Finishing",
      "LongThrows",
      "Strength",
      "Heading",
      "JumpingReach",
      "Bravery",
      "Movement",
      "Anticipation",
      "Passing",
      "Vision",
      "Decisions",
      "Pace",
      "Acceleration",
      "Dribbling",
      "Marking",
      "Positioning",
      "Concentration",
      "Balance",
      "Aggression",
      "Tackling",
    ].map((k) => [k, v]),
  );

describe("coups de pied arrêtés", () => {
  it("un droitier tire rentrant depuis la gauche, sortant depuis la droite", () => {
    const r = p(
      "r",
      "MC",
      { Corners: 16, Crossing: 14, Technique: 14 },
      "Droit",
    );
    expect(cornerScore(r, "left", "in")).toBeGreaterThan(
      cornerScore(r, "left", "out")!,
    );
    expect(cornerScore(r, "right", "out")).toBeGreaterThan(
      cornerScore(r, "right", "in")!,
    );
    const only = p(
      "o",
      "MC",
      { Corners: 16, Crossing: 14, Technique: 14 },
      "Gauche uniquement",
    );
    expect(
      cornerScore(only, "left", "out")! - cornerScore(only, "left", "in")!,
    ).toBe(4);
  });

  it("écarte le gardien et classe les joueurs de tête", () => {
    const xi = [
      p("gb", "GB", { ...flat(20) }),
      p("dc1", "DC", {
        ...flat(10),
        Heading: 18,
        JumpingReach: 18,
        Strength: 16,
      }),
      p("dc2", "DC", {
        ...flat(10),
        Heading: 16,
        JumpingReach: 17,
        Strength: 15,
      }),
      p("bt", "BT", {
        ...flat(10),
        Heading: 16,
        JumpingReach: 16,
        Strength: 16,
        Finishing: 17,
      }),
      p(
        "mc",
        "MC",
        {
          ...flat(10),
          Corners: 17,
          Crossing: 15,
          FreeKicks: 16,
          Technique: 15,
        },
        "Droit",
      ),
      p("ml", "ML", { ...flat(10), Corners: 15, Crossing: 16 }, "Gauche"),
    ];
    const plan = setPiecePlan(xi);
    expect(
      plan.groups.aerialThreats.map((r) => r.player.id).slice(0, 3),
    ).toEqual(["dc1", "dc2", "bt"]);
    expect(
      Object.values(plan.takers)
        .flat()
        .some((r) => r.player.id === "gb"),
    ).toBe(false);
    expect(plan.corners.left).toMatchObject({
      swing: "in",
      taker: { player: { id: "mc" } },
    });
    expect(
      plan.advice.some(
        (a) => a.area === "attCorner" && a.key === "manyHeaders",
      ),
    ).toBe(true);
    expect(
      plan.advice.some((a) => a.area === "directFk" && a.key === "shoot"),
    ).toBe(true);
  });
});
