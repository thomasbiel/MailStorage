export type SortColumn = "receivedAt" | "subject" | "sender" | "sizeBytes";
export type SortDirection = "asc" | "desc";

export interface ArchiveState {
  flag: string;
  trash: boolean;
  search: string;
  sort: SortColumn;
  direction: SortDirection;
  offset: number;
}

export const MAX_SEARCH_LENGTH = 500;
export const INBOX_FLAG_NAME = "Inbox";

export function readArchiveState(parameters: URLSearchParams): ArchiveState {
  const sort = parameters.get("sort");
  const direction = parameters.get("direction");
  const offset = Number(parameters.get("offset") ?? 0);

  const trash = parameters.get("trash") === "true";
  const flag = parameters.get("flag");
  const selectedFlag = !flag || flag.toLowerCase() === INBOX_FLAG_NAME.toLowerCase() ? INBOX_FLAG_NAME : flag;
  return {
    flag: trash ? "" : selectedFlag,
    trash,
    search: (parameters.get("search") ?? "").slice(0, MAX_SEARCH_LENGTH),
    sort: sort === "subject" || sort === "sender" || sort === "sizeBytes" ? sort : "receivedAt",
    direction: direction === "asc" ? "asc" : "desc",
    offset: Number.isSafeInteger(offset) && offset > 0 && offset <= 2_147_483_647 ? offset : 0
  };
}

export function writeArchiveState(state: ArchiveState): URLSearchParams {
  const parameters = new URLSearchParams();
  if (state.trash) {
    parameters.set("trash", "true");
  } else {
    parameters.set("flag", state.flag || INBOX_FLAG_NAME);
  }
  if (state.search.trim()) {
    parameters.set("search", state.search.trim());
  }
  parameters.set("sort", state.sort);
  parameters.set("direction", state.direction);
  if (state.offset) {
    parameters.set("offset", String(state.offset));
  }
  return parameters;
}

export function changeSort(state: ArchiveState, column: SortColumn): ArchiveState {
  const direction = state.sort === column
    ? state.direction === "asc" ? "desc" : "asc"
    : column === "receivedAt" ? "desc" : "asc";

  return { ...state, sort: column, direction, offset: 0 };
}
