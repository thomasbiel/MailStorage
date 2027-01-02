import { dismissOnOutsideClick, handleContextMenuKey, showContextMenu } from "./context-menu";

export class PopoverMenuController {
  private dismiss?: () => void;

  constructor(
    private readonly menu: () => HTMLElement,
    private readonly trigger: () => HTMLElement | null,
    private readonly onOpenChange: (open: boolean) => void
  ) {}

  readonly handleToggle = (event: ToggleEvent) => {
    if (event.newState === "closed") {
      this.disposeDismiss();
      this.onOpenChange(false);
      return;
    }

    this.onOpenChange(true);
    const trigger = this.trigger();
    if (!trigger) return;

    this.disposeDismiss();
    const menu = this.menu();
    this.dismiss = dismissOnOutsideClick(menu, trigger, this.close);
    showContextMenu(menu, trigger, new MouseEvent("click"), "end");
  };

  readonly handleKey = (event: KeyboardEvent) => {
    handleContextMenuKey(event, this.close);
  };

  readonly close = () => {
    this.disposeDismiss();
    this.onOpenChange(false);
    const menu = this.menu();
    if (menu.matches(":popover-open")) menu.hidePopover();
    this.trigger()?.focus({ preventScroll: true });
  };

  dispose() {
    this.disposeDismiss();
  }

  private disposeDismiss() {
    this.dismiss?.();
    this.dismiss = undefined;
  }
}
