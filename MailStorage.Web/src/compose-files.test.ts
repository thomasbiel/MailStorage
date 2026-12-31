import { describe, expect, it } from "vitest";
import {
  MAX_COMPOSE_ATTACHMENT_BYTES,
  MAX_COMPOSE_ATTACHMENTS,
  MAX_COMPOSE_TOTAL_BYTES,
  validateComposeFiles
} from "./compose-files";

describe("compose attachments", () => {
  it("accepts small files within limits", () => {
    expect(validateComposeFiles([{ name: "a.txt", size: 10 }], 0, 0)).toBeUndefined();
  });

  it("rejects too many attachments", () => {
    expect(validateComposeFiles(
      Array.from({ length: MAX_COMPOSE_ATTACHMENTS }, (_, index) => ({ name: `${index}.txt`, size: 1 })),
      1,
      0
    )).toContain("höchstens");
  });

  it("rejects oversized single files and totals", () => {
    expect(validateComposeFiles([{ name: "big.bin", size: MAX_COMPOSE_ATTACHMENT_BYTES + 1 }], 0, 0))
      .toContain("zu groß");
    expect(validateComposeFiles(
      [{ name: "first.bin", size: MAX_COMPOSE_TOTAL_BYTES / 2 }],
      1,
      MAX_COMPOSE_TOTAL_BYTES / 2 + 1
    )).toContain("zusammen");
  });
});
