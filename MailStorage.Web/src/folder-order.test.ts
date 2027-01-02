import { expect, it } from "vitest";
import { reorderFolderIds } from "./folder-order";

it("reorders folders before or after the target without mutating the input", () => {
  const ids = [1, 2, 3, 4];
  expect(reorderFolderIds(ids, 1, 3, false)).toEqual([2, 1, 3, 4]);
  expect(reorderFolderIds(ids, 4, 2, true)).toEqual([1, 2, 4, 3]);
  expect(ids).toEqual([1, 2, 3, 4]);
});

it("keeps the order for invalid or no-op moves", () => {
  expect(reorderFolderIds([1, 2], 1, 1, true)).toEqual([1, 2]);
  expect(reorderFolderIds([1, 2], 9, 2, true)).toEqual([1, 2]);
  expect(reorderFolderIds([1, 2], 1, 9, true)).toEqual([1, 2]);
});
