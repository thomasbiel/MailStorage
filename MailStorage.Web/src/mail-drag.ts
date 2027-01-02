import { MAX_PAGE_SIZE } from "./mail-paging";

export const MESSAGE_DRAG_TYPE = "application/x-mailstorage-message-ids";

export function startMessageDrag(event: DragEvent, ids: readonly number[]): void {
  if (event.dataTransfer) {
    event.dataTransfer.effectAllowed = "move";
    event.dataTransfer.setData(MESSAGE_DRAG_TYPE, JSON.stringify(ids));
  }
}

export function isMessageDrag(event: DragEvent): boolean {
  return event.dataTransfer?.types.includes(MESSAGE_DRAG_TYPE) ?? false;
}

export function readDroppedMessages(event: DragEvent): number[] {
  const raw = event.dataTransfer?.getData(MESSAGE_DRAG_TYPE);
  if (!raw) return [];

  try {
    const ids: unknown = JSON.parse(raw);
    if (
      Array.isArray(ids) &&
      ids.length <= MAX_PAGE_SIZE &&
      ids.every((id) => typeof id === "number" && Number.isSafeInteger(id) && id > 0)
    ) {
      return [...new Set<number>(ids)];
    }
  } catch {
    return [];
  }
  return [];
}
