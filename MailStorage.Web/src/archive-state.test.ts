import { describe, expect, it } from "vitest";
import { changeSort, readArchiveState, writeArchiveState } from "./archive-state";

describe("archive selection", () => {
  it("selects the inbox by default and sends it as the flag filter", () => {
    const state = readArchiveState(new URLSearchParams());
    expect(state.flag).toBe("Inbox");
    expect(writeArchiveState(state).get("flag")).toBe("Inbox");
  });

  it("round trips text search and an active flag together", () => {
    const state = readArchiveState(new URLSearchParams("flag=Haus&search=Garten%20Plan&sort=sender&direction=asc"));
    expect(readArchiveState(writeArchiveState(state))).toEqual(state);
    expect(state).toMatchObject({ flag: "Haus", search: "Garten Plan", sort: "sender", direction: "asc" });
  });

  it("keeps the flag and search when sorting and restarts at the first page", () => {
    const state = readArchiveState(new URLSearchParams("flag=Haus&search=Garten&offset=75"));
    const sorted = changeSort(state, "subject");
    expect(sorted).toMatchObject({ flag: "Haus", search: "Garten", sort: "subject", direction: "asc", offset: 0 });
    expect(changeSort(sorted, "subject").direction).toBe("desc");
  });
});
