export type SortColumn = "receivedAt" | "subject" | "sender" | "sizeBytes" | "hasAttachments";
export type SortDirection = "asc" | "desc";

export type FolderType = "custom" | "inbox" | "sent" | "trash";
export type SystemFolderType = Exclude<FolderType, "custom">;

export type FolderSelection = { id: number } | { systemType: SystemFolderType } | { legacyName: string };

export const INBOX_SELECTION: FolderSelection = { systemType: "inbox" };

export interface ArchiveState {
  folder: FolderSelection;
  search: string;
  sort: SortColumn;
  direction: SortDirection;
  offset: number;
}

export const MAX_SEARCH_LENGTH = 500;

export function readArchiveState(parameters: URLSearchParams): ArchiveState {
  const sort = parameters.get("sort");
  const direction = parameters.get("direction");
  const offset = Number(parameters.get("offset") ?? 0);

  return {
    folder: readFolderSelection(parameters),
    search: (parameters.get("search") ?? "").slice(0, MAX_SEARCH_LENGTH),
    sort:
      sort === "subject" || sort === "sender" || sort === "sizeBytes" || sort === "hasAttachments"
        ? sort
        : "receivedAt",
    direction: direction === "asc" ? "asc" : "desc",
    offset: Number.isSafeInteger(offset) && offset > 0 && offset <= 2_147_483_647 ? offset : 0
  };
}

export function writeArchiveState(state: ArchiveState): URLSearchParams {
  const parameters = new URLSearchParams();
  const folder = state.folder;
  if ("id" in folder) {
    parameters.set("folderId", String(folder.id));
  } else if ("systemType" in folder) {
    parameters.set("systemFolder", folder.systemType);
  } else {
    parameters.set("folder", folder.legacyName);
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
  const direction =
    state.sort === column
      ? state.direction === "asc"
        ? "desc"
        : "asc"
      : column === "receivedAt" || column === "hasAttachments"
        ? "desc"
        : "asc";

  return { ...state, sort: column, direction, offset: 0 };
}

function readFolderSelection(parameters: URLSearchParams): FolderSelection {
  const id = Number(parameters.get("folderId"));
  if (Number.isSafeInteger(id) && id > 0) return { id };

  const systemType = parameters.get("systemFolder");
  if (systemType === "inbox" || systemType === "sent" || systemType === "trash") return { systemType };
  if (parameters.get("trash") === "true") return { systemType: "trash" };

  const legacyName = parameters.get("folder") ?? parameters.get("flag");
  return legacyName ? { legacyName } : INBOX_SELECTION;
}
