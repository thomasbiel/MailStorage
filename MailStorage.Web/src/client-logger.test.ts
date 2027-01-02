import { afterEach, expect, it, vi } from "vitest";
import { reportClientError } from "./client-logger";

afterEach(() => {
  vi.restoreAllMocks();
});

it("reports errors with context and stack details", () => {
  const spy = vi.spyOn(console, "error").mockImplementation(() => undefined);
  const error = new Error("Kaputt");

  reportClientError("Test", error);

  expect(spy).toHaveBeenCalledWith("[MailStorage] Test", {
    name: "Error",
    message: "Kaputt",
    stack: error.stack
  });
});

it("reports unknown rejection values unchanged", () => {
  const spy = vi.spyOn(console, "error").mockImplementation(() => undefined);

  reportClientError("Test", "unerwartet");

  expect(spy).toHaveBeenCalledWith("[MailStorage] Test", "unerwartet");
});
