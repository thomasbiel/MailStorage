export function reorderFolderIds(ids: readonly number[], source: number, target: number, after: boolean): number[] {
  if (source === target || !ids.includes(source) || !ids.includes(target)) {
    return [...ids];
  }

  const updated = ids.filter((id) => id !== source);
  updated.splice(updated.indexOf(target) + (after ? 1 : 0), 0, source);
  return updated;
}
