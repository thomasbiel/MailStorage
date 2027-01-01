export function isContextMenuShortcut(event: KeyboardEvent) {
  return event.key === "ContextMenu" || (event.shiftKey && event.key === "F10");
}

export function showContextMenu(
  menu: HTMLElement,
  trigger: HTMLElement,
  event: MouseEvent | KeyboardEvent,
  alignment: "start" | "end" = "start"
) {
  const bounds = trigger.getBoundingClientRect();
  const rightClick = event instanceof MouseEvent && event.button === 2;
  const y = rightClick ? event.clientY : bounds.bottom + 3;
  if (!menu.matches(":popover-open")) {
    trigger.focus({ preventScroll: true });
    menu.showPopover();
  }
  const margin = 4;
  const x = rightClick ? event.clientX : alignment === "end" ? bounds.right - menu.offsetWidth : bounds.left;
  menu.style.left = `${Math.max(margin, Math.min(x, window.innerWidth - menu.offsetWidth - margin))}px`;
  menu.style.top = `${Math.max(margin, Math.min(y, window.innerHeight - menu.offsetHeight - margin))}px`;
  menu.querySelector<HTMLElement>('[role="menuitem"]')?.focus({ preventScroll: true });
}

export function dismissOnOutsideClick(
  menu: HTMLElement,
  trigger: HTMLElement | null,
  close: () => void
): () => void {
  const onPointerDown = (event: PointerEvent) => {
    const target = event.target;
    if (target instanceof Node && (menu.contains(target) || trigger?.contains(target))) {
      return;
    }

    close();
  };
  const onBlur = () => close();
  document.addEventListener("pointerdown", onPointerDown, true);
  window.addEventListener("blur", onBlur);
  return () => {
    document.removeEventListener("pointerdown", onPointerDown, true);
    window.removeEventListener("blur", onBlur);
  };
}

export function handleContextMenuKey(event: KeyboardEvent, close: () => void) {
  if (event.key === "Escape" || event.key === "Tab") {
    if (event.key === "Escape") event.preventDefault();
    close();
    return;
  }
  if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;

  event.preventDefault();
  const menu = event.currentTarget as HTMLElement;
  const items = Array.from(menu.querySelectorAll<HTMLElement>('[role="menuitem"]:not(:disabled)'));
  const index = items.findIndex(item => item === document.activeElement);
  const step = event.key === "ArrowDown" ? 1 : -1;
  items[(index + step + items.length) % items.length]?.focus();
}
