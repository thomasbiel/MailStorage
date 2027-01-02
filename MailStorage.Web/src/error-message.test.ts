import { expect, it } from "vitest";
import { errorMessage } from "./error-message";

it("returns the message of errors and falls back for unknown values", () => {
  expect(errorMessage(new Error("Fehler"), "Fallback")).toBe("Fehler");
  expect(errorMessage("kein Fehlerobjekt", "Fallback")).toBe("Fallback");
  expect(errorMessage(undefined, "Fallback")).toBe("Fallback");
});
