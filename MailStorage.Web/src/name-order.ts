const nameOrder = new Intl.Collator("de-DE", { sensitivity: "accent" });

export function sortByName<T extends { id: number; name: string }>(items: readonly T[]): T[] {
  return [...items].sort((left, right) => nameOrder.compare(left.name, right.name) || left.id - right.id);
}
