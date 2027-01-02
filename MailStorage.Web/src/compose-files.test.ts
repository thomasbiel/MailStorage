import { afterEach, describe, expect, it, vi } from "vitest";
import {
  MAX_COMPOSE_ATTACHMENT_BYTES,
  MAX_COMPOSE_ATTACHMENTS,
  MAX_COMPOSE_TOTAL_BYTES,
  readFileAsBase64,
  validateComposeFiles
} from "./compose-files";

class TestFileReader {
  result: string | null = null;
  error: unknown = null;
  onload: (() => void) | null = null;
  onerror: (() => void) | null = null;

  constructor(
    private readonly outcome: { result?: string; error?: unknown } = { result: "data:text/plain;base64,SGFsbG8=" }
  ) {}

  readAsDataURL() {
    if (this.outcome.error) {
      this.error = this.outcome.error;
      this.onerror?.();
      return;
    }
    this.result = this.outcome.result ?? null;
    this.onload?.();
  }
}

afterEach(() => {
  vi.unstubAllGlobals();
});

describe("compose attachments", () => {
  it("reads base64 data URLs and handles invalid or failed reads", async () => {
    vi.stubGlobal("FileReader", TestFileReader);
    await expect(readFileAsBase64(new Blob(["Hallo"]))).resolves.toBe("SGFsbG8=");

    vi.stubGlobal(
      "FileReader",
      class extends TestFileReader {
        constructor() {
          super({ result: "data" });
        }
      }
    );
    await expect(readFileAsBase64(new Blob(["Hallo"]))).resolves.toBe("");

    const failure = new Error("read failed");
    vi.stubGlobal(
      "FileReader",
      class extends TestFileReader {
        constructor() {
          super({ error: failure });
        }
      }
    );
    await expect(readFileAsBase64(new Blob(["Hallo"]))).rejects.toBe(failure);
  });

  it("accepts small files within limits", () => {
    expect(validateComposeFiles([{ name: "a.txt", size: 10 }], 0, 0)).toBeUndefined();
  });

  it("rejects too many attachments", () => {
    expect(
      validateComposeFiles(
        Array.from({ length: MAX_COMPOSE_ATTACHMENTS }, (_, index) => ({ name: `${index}.txt`, size: 1 })),
        1,
        0
      )
    ).toContain("höchstens");
  });

  it("rejects oversized single files and totals", () => {
    expect(validateComposeFiles([{ name: "big.bin", size: MAX_COMPOSE_ATTACHMENT_BYTES + 1 }], 0, 0)).toContain(
      "zu groß"
    );
    expect(
      validateComposeFiles(
        [{ name: "first.bin", size: MAX_COMPOSE_TOTAL_BYTES / 2 }],
        1,
        MAX_COMPOSE_TOTAL_BYTES / 2 + 1
      )
    ).toContain("zusammen");
  });
});
