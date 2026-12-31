import { describe, expect, it } from "vitest";
import { describeRetentionDays, formatRetentionDays, parseRetentionDays } from "./folder-retention";

describe("folder retention form", () => {
  it("treats an empty value as unlimited", () => {
    expect(parseRetentionDays("")).toBeNull();
    expect(parseRetentionDays("   ")).toBeNull();
    expect(formatRetentionDays(null)).toBe("");
    expect(formatRetentionDays(undefined)).toBe("");
    expect(describeRetentionDays(null)).toBe("keine");
    expect(describeRetentionDays(undefined)).toBe("keine");
    expect(describeRetentionDays(90)).toBe("90 Tage");
  });

  it("accepts positive whole numbers of days", () => {
    expect(parseRetentionDays(" 30 ")).toBe(30);
    expect(parseRetentionDays("36500")).toBe(36500);
    expect(formatRetentionDays(90)).toBe("90");
  });

  it("rejects zero, negative, fractional and oversized values", () => {
    expect(parseRetentionDays("0")).toBeUndefined();
    expect(parseRetentionDays("-3")).toBeUndefined();
    expect(parseRetentionDays("1.5")).toBeUndefined();
    expect(parseRetentionDays("36501")).toBeUndefined();
    expect(parseRetentionDays("abc")).toBeUndefined();
  });
});
