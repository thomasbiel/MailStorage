export const DEFAULT_PAGE_SIZE = 25;
export const MAX_PAGE_SIZE = 250;

export function fitMessagePage(
  availableHeight: number,
  rowHeight: number,
  paginationHeight: number,
  total: number
): number {
  const withoutPagination = Math.floor(availableHeight / rowHeight);
  const capacity =
    total <= Math.min(withoutPagination, MAX_PAGE_SIZE)
      ? withoutPagination
      : Math.floor((availableHeight - paginationHeight) / rowHeight);
  return Math.max(1, Math.min(MAX_PAGE_SIZE, capacity));
}
