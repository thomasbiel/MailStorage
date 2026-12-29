import { LitElement, html, nothing } from "lit";
import { customElement, property, state } from "lit/decorators.js";
import { repeat } from "lit/directives/repeat.js";
import type { ArchiveFlag } from "./archive-api";
import { reorderFlagIds } from "./flag-order";
import { isMessageDrag, readDroppedMessage } from "./mail-drag";

const FLAG_DRAG_TYPE = "application/x-mailstorage-flag-id";

@customElement("mail-flag-list")
export class FlagList extends LitElement {
  @property({ attribute: false }) accessor flags: readonly ArchiveFlag[] = [];
  @property() accessor selected = "";
  @property({ type: Boolean }) accessor trashSelected = false;
  @property({ type: Boolean }) accessor managing = false;
  @property({ type: Boolean }) accessor managingRules = false;
  @property({ type: Boolean }) accessor savingOrder = false;
  @state() private accessor dropTarget: ArchiveFlag | undefined;
  @state() private accessor draggedFlag: number | undefined;
  @state() private accessor flagPlacement: { id: number; after: boolean } | undefined;

  protected override createRenderRoot() {
    return this;
  }

  protected override render() {
    const trash = this.flags.find(flag => flag.isTrash);
    return html`
      <nav aria-label="Flags">
        ${repeat(this.flags.filter(flag => flag.id !== null), flag => flag.id,
          flag => this.renderFlag(flag, flag.id!, trash?.name))}
        ${trash ? html`
          <div class="trash-folder">
            <button class="flag-button ${this.dropTarget === trash ? "drop-target" : ""}"
              aria-pressed=${!this.managing && this.trashSelected}
              @click=${() => this.dispatchEvent(new CustomEvent("trash-select"))}
              @dragover=${(event: DragEvent) => this.highlightDrop(event, trash)}
              @dragleave=${this.clearDropTarget}
              @drop=${(event: DragEvent) => this.drop(event, trash)}>
              <span class="flag-icon trash-icon" aria-hidden="true"></span>
              ${this.renderLabel(trash)}
            </button>
          </div>
        ` : nothing}
        <div class="trash-folder">
          <button class="flag-button" aria-pressed=${this.managing}
            @click=${() => this.dispatchEvent(new CustomEvent("flag-manage"))}>
            <span class="flag-icon all-icon" aria-hidden="true"></span>
            <span class="flag-name">Flags verwalten</span>
          </button>
          <button class="flag-button" aria-pressed=${this.managingRules}
            @click=${() => this.dispatchEvent(new CustomEvent("rule-manage"))}>
            <span class="flag-icon all-icon" aria-hidden="true"></span>
            <span class="flag-name">Regeln verwalten</span>
          </button>
        </div>
      </nav>
    `;
  }

  private renderFlag(flag: ArchiveFlag, id: number, trashName: string | undefined) {
    const placement = this.flagPlacement?.id === id
      ? this.flagPlacement.after ? "flag-after" : "flag-before"
      : "";
    const name = flag.name === trashName ? `${flag.name} (Import)` : flag.name;

    return html`
      <div class="flag-row ${placement}" @dragover=${(event: DragEvent) => this.highlightFlagOrder(event, id)}
        @dragleave=${this.clearPlacementOnLeave} @drop=${(event: DragEvent) => this.placeFlag(event, id)}>
        <button
          class="flag-button ${this.dropTarget === flag ? "drop-target" : ""}"
          aria-pressed=${!this.managing && !this.trashSelected && this.selected === flag.name}
          title=${name}
          @click=${() => this.select(flag.name)}
          @dragover=${(event: DragEvent) => this.highlightDrop(event, flag)}
          @dragleave=${this.clearDropTarget}
          @drop=${(event: DragEvent) => this.drop(event, flag)}
        >
          <span class="flag-icon" aria-hidden="true"></span>
          ${this.renderLabel(flag, name)}
        </button>
        <button class="flag-grip" aria-label=${`${flag.name} verschieben`}
          title="Ziehen oder Pfeiltasten verwenden" aria-keyshortcuts="ArrowUp ArrowDown"
          ?disabled=${this.savingOrder} draggable=${String(!this.savingOrder)}
          @dragstart=${(event: DragEvent) => this.startFlagDrag(event, id)}
          @dragend=${this.clearFlagDrag}
          @keydown=${(event: KeyboardEvent) => this.moveWithKeyboard(event, id)}>
          <span aria-hidden="true"></span>
        </button>
      </div>
    `;
  }

  private renderLabel(flag: ArchiveFlag, name = flag.name) {
    const unread = flag.unreadCount.toLocaleString("de-DE");
    const total = flag.count.toLocaleString("de-DE");
    return html`
      <span class="flag-label">
        <span class="flag-name">${name}</span>
        <span class="flag-count">${unread} / ${total}</span>
      </span>
    `;
  }

  private startFlagDrag(event: DragEvent, id: number) {
    if (!event.dataTransfer || this.savingOrder) {
      event.preventDefault();
      return;
    }
    this.draggedFlag = id;
    event.dataTransfer.effectAllowed = "move";
    event.dataTransfer.setData(FLAG_DRAG_TYPE, String(id));
  }

  private highlightFlagOrder(event: DragEvent, id: number) {
    if (!event.dataTransfer?.types.includes(FLAG_DRAG_TYPE) || this.savingOrder) {
      return;
    }
    event.preventDefault();
    event.dataTransfer.dropEffect = "move";
    this.flagPlacement = id === this.draggedFlag ? undefined : { id, after: this.isBelowMidpoint(event) };
  }

  private clearPlacementOnLeave(event: DragEvent) {
    const row = event.currentTarget as HTMLElement;
    if (!(event.relatedTarget instanceof Node) || !row.contains(event.relatedTarget)) {
      this.flagPlacement = undefined;
    }
  }

  private clearFlagDrag() {
    this.flagPlacement = undefined;
    this.draggedFlag = undefined;
  }

  private placeFlag(event: DragEvent, target: number) {
    if (!event.dataTransfer?.types.includes(FLAG_DRAG_TYPE) || this.savingOrder) {
      return;
    }
    event.preventDefault();
    const source = Number(event.dataTransfer.getData(FLAG_DRAG_TYPE));
    this.clearFlagDrag();
    if (Number.isSafeInteger(source) && source > 0) {
      this.requestOrder(source, target, this.isBelowMidpoint(event));
    }
  }

  private isBelowMidpoint(event: DragEvent) {
    const bounds = (event.currentTarget as HTMLElement).getBoundingClientRect();
    return event.clientY > bounds.top + bounds.height / 2;
  }

  private moveWithKeyboard(event: KeyboardEvent, id: number) {
    if (this.savingOrder || (event.key !== "ArrowUp" && event.key !== "ArrowDown")) {
      return;
    }
    event.preventDefault();
    const ids = this.orderedIds();
    const down = event.key === "ArrowDown";
    const target = ids[ids.indexOf(id) + (down ? 1 : -1)];
    if (target !== undefined) {
      this.requestOrder(id, target, down);
    }
  }

  private orderedIds() {
    return this.flags.flatMap(flag => flag.id === null ? [] : [flag.id]);
  }

  private requestOrder(source: number, target: number, after: boolean) {
    const ids = this.orderedIds();
    const order = reorderFlagIds(ids, source, target, after);
    if (order.some((id, index) => id !== ids[index])) {
      this.dispatchEvent(new CustomEvent("flag-order", { detail: order }));
    }
  }

  private select(flag: string) {
    this.dispatchEvent(new CustomEvent("flag-select", { detail: flag }));
  }

  private highlightDrop(event: DragEvent, flag: ArchiveFlag) {
    if (isMessageDrag(event)) {
      event.preventDefault();
      if (event.dataTransfer) {
        event.dataTransfer.dropEffect = flag.isTrash ? "move" : "copy";
      }
      this.dropTarget = flag;
    }
  }

  private clearDropTarget() {
    this.dropTarget = undefined;
  }

  private drop(event: DragEvent, flag: ArchiveFlag) {
    if (!isMessageDrag(event)) {
      return;
    }
    event.preventDefault();
    this.clearDropTarget();
    const id = readDroppedMessage(event);
    if (id === undefined) return;

    if (flag.isTrash) {
      this.dispatchEvent(new CustomEvent("trash-drop", { detail: id }));
    } else {
      this.dispatchEvent(new CustomEvent("flag-drop", { detail: { id, flag: flag.name } }));
    }
  }
}
