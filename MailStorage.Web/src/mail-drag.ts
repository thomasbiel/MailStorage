export const MESSAGE_DRAG_TYPE = "application/x-mailstorage-message-id";

export function startMessageDrag(event: DragEvent, id: number): void {
  if (event.dataTransfer) {
    event.dataTransfer.effectAllowed = "copyMove";
    event.dataTransfer.setData(MESSAGE_DRAG_TYPE, String(id));
  }
}

export function isMessageDrag(event: DragEvent): boolean {
  return event.dataTransfer?.types.includes(MESSAGE_DRAG_TYPE) ?? false;
}

export function readDroppedMessage(event: DragEvent): number | undefined {
  const id = Number(event.dataTransfer?.getData(MESSAGE_DRAG_TYPE));
  return Number.isSafeInteger(id) && id > 0 ? id : undefined;
}
