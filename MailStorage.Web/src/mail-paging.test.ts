import { expect, it } from "vitest";
import { fitMessagePage, MAX_PAGE_SIZE } from "./mail-paging";

it("fits rows into the available height with and without pagination", () => {
  expect(fitMessagePage(500, 25, 37, 10)).toBe(20);
  expect(fitMessagePage(500, 25, 37, 30)).toBe(18);
  expect(fitMessagePage(1, 25, 37, 30)).toBe(1);
  expect(fitMessagePage(100_000, 25, 37, 1000)).toBe(MAX_PAGE_SIZE);
});
