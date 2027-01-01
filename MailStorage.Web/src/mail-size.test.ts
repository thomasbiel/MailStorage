import { expect, it } from "vitest";
import { formatMailSize, isLargeMailSize } from "./mail-size";

it("formats mail sizes with decimal units", () => {
  expect(formatMailSize(null)).toBe("-");
  expect(formatMailSize(800)).toBe("800 B");
  expect(formatMailSize(1_500_000)).toBe("1,5 MB");
});

it("marks messages of at least one megabyte as large", () => {
  expect(isLargeMailSize(null)).toBe(false);
  expect(isLargeMailSize(999_999)).toBe(false);
  expect(isLargeMailSize(1_000_000)).toBe(true);
  expect(isLargeMailSize(1_500_000)).toBe(true);
});
