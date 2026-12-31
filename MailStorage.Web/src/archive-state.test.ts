import { describe, expect, it } from "vitest";
import { changeSort, readArchiveState, writeArchiveState } from "./archive-state";

describe("archive selection", () => {
  it("selects the inbox by default and sends it as the folder filter", () => {
    const state = readArchiveState(new URLSearchParams());
    expect(state.folder).toEqual({ systemType: "inbox" });
    expect(writeArchiveState(state).get("systemFolder")).toBe("inbox");
  });

  it("round trips text search and an active folder together", () => {
    const state = readArchiveState(new URLSearchParams("folderId=7&search=Garten%20Plan&sort=sender&direction=asc"));
    expect(readArchiveState(writeArchiveState(state))).toEqual(state);
    expect(state).toMatchObject({ folder: { id: 7 }, search: "Garten Plan", sort: "sender", direction: "asc" });
  });

  it("accepts old mailbox links as read filters", () => {
    expect(readArchiveState(new URLSearchParams("flag=Haus")).folder).toEqual({ legacyName: "Haus" });
    expect(readArchiveState(new URLSearchParams("trash=true")).folder).toEqual({ systemType: "trash" });
  });

  it("keeps the folder and search when sorting and restarts at the first page", () => {
    const state = readArchiveState(new URLSearchParams("folderId=7&search=Garten&offset=75"));
    const sorted = changeSort(state, "subject");
    expect(sorted).toMatchObject({ folder: { id: 7 }, search: "Garten", sort: "subject", direction: "asc", offset: 0 });
    expect(changeSort(sorted, "subject").direction).toBe("desc");
  });
});
