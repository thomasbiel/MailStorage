import { expect, it } from "vitest";
import { sortByName } from "./name-order";

it("sorts names using German collation and breaks ties by id", () => {
  const items = [
    { id: 3, name: "Zahlungen" },
    { id: 2, name: "Änderungen" },
    { id: 1, name: "beta" },
    { id: 4, name: "beta" }
  ];
  expect(sortByName(items).map((item) => item.id)).toEqual([2, 1, 4, 3]);
  expect(items.map((item) => item.id)).toEqual([3, 2, 1, 4]);
});
