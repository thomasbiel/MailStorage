import { describe, expect, it } from "vitest";
import { EMOJI_CATEGORIES, searchEmojiEntries } from "./emoji-data";

describe("emoji data", () => {
  it("provides unique non-empty categories with named emoji choices", () => {
    const ids = EMOJI_CATEGORIES.map((category) => category.id);
    expect(new Set(ids).size).toBe(ids.length);
    for (const category of EMOJI_CATEGORIES) {
      expect(category.label.length).toBeGreaterThan(0);
      expect(category.emojis.length).toBeGreaterThan(0);
      for (const entry of category.emojis) {
        expect(entry.emoji.length).toBeGreaterThan(0);
        expect(entry.name.length).toBeGreaterThan(0);
      }
    }
  });

  it("finds emojis by German and English names and keywords across categories", () => {
    expect(searchEmojiEntries("Pizza").map((entry) => entry.emoji)).toContain("🍕");
    expect(searchEmojiEntries("herz").some((entry) => entry.emoji === "❤️")).toBe(true);
    expect(
      searchEmojiEntries("grussen").some(
        (entry) => entry.keywords.includes("grüßen") || entry.name.toLowerCase().includes("grüßen")
      )
    ).toBe(true);
    expect(searchEmojiEntries("facepalm").map((entry) => entry.emoji)).toContain("🤦");
    expect(searchEmojiEntries("shrug").map((entry) => entry.emoji)).toContain("🤷");
    expect(searchEmojiEntries("   ")).toEqual([]);
  });
});
