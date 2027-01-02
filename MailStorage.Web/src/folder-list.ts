import { LitElement, html, nothing } from "lit";
import { customElement, property, state } from "lit/decorators.js";
import { repeat } from "lit/directives/repeat.js";
import type { ArchiveFolder } from "./archive-api";
import { reorderFolderIds } from "./folder-order";
import { isMessageDrag, readDroppedMessages } from "./mail-drag";

const FOLDER_DRAG_TYPE = "application/x-mailstorage-folder-id";

@customElement("mail-folder-list")
export class FolderList extends LitElement {
  @property({ attribute: false }) accessor folders: readonly ArchiveFolder[] = [];
  @property({ attribute: false }) accessor selectedId: number | undefined;
  @property({ type: Boolean }) accessor managing = false;
  @property({ type: Boolean }) accessor managingRules = false;
  @property({ type: Boolean }) accessor managingAccounts = false;
  @property({ type: Boolean }) accessor savingOrder = false;
  @state() private accessor dropTarget: ArchiveFolder | undefined;
  @state() private accessor draggedFolder: number | undefined;
  @state() private accessor folderPlacement: { id: number; after: boolean } | undefined;

  protected override createRenderRoot() {
    return this;
  }

  protected override render() {
    const trash = this.folders.find((folder) => folder.type === "trash");
    return html`
      <nav aria-label="Ordner">
        ${repeat(
          this.folders.filter((folder) => folder.type !== "trash"),
          (folder) => folder.id,
          (folder) => this.renderFolder(folder)
        )}
        ${
          trash
            ? html`
                <div class="trash-folder">
                  <button
                    class="folder-button ${this.dropTarget === trash ? "drop-target" : ""}"
                    aria-pressed=${!this.managing && this.selectedId === trash.id}
                    @click=${() => this.select(trash.id)}
                    @dragover=${(event: DragEvent) => this.highlightDrop(event, trash)}
                    @dragleave=${this.clearDropTarget}
                    @drop=${(event: DragEvent) => this.drop(event, trash)}
                  >
                    <span class="folder-icon trash-icon" aria-hidden="true"></span>
                    ${this.renderLabel(trash)}
                  </button>
                </div>
              `
            : nothing
        }
        <div class="settings-nav">
          <p class="settings-label">Einstellungen</p>
          <button
            class="folder-button"
            aria-pressed=${this.managing}
            title="Ordner verwalten"
            @click=${() => this.dispatchEvent(new CustomEvent("folder-manage"))}
          >
            <span class="folder-icon" aria-hidden="true"></span>
            <span class="folder-name">Ordner</span>
          </button>
          <button
            class="folder-button"
            aria-pressed=${this.managingRules}
            title="Regeln verwalten"
            @click=${() => this.dispatchEvent(new CustomEvent("rule-manage"))}
          >
            <span class="settings-icon rules-icon" aria-hidden="true"></span>
            <span class="folder-name">Regeln</span>
          </button>
          <button
            class="folder-button"
            aria-pressed=${this.managingAccounts}
            title="Konten verwalten"
            @click=${() => this.dispatchEvent(new CustomEvent("account-manage"))}
          >
            <span class="settings-icon accounts-icon" aria-hidden="true"></span>
            <span class="folder-name">Konten</span>
          </button>
        </div>
      </nav>
    `;
  }

  private renderFolder(folder: ArchiveFolder) {
    const { id, name } = folder;
    const placement =
      this.folderPlacement?.id === id ? (this.folderPlacement.after ? "folder-after" : "folder-before") : "";

    return html`
      <div
        class="folder-row ${placement}"
        @dragover=${(event: DragEvent) => this.highlightFolderOrder(event, id)}
        @dragleave=${this.clearPlacementOnLeave}
        @drop=${(event: DragEvent) => this.placeFolder(event, id)}
      >
        <button
          class="folder-button ${this.dropTarget === folder ? "drop-target" : ""}"
          aria-pressed=${!this.managing && this.selectedId === folder.id}
          title=${name}
          @click=${() => this.select(folder.id)}
          @dragover=${(event: DragEvent) => this.highlightDrop(event, folder)}
          @dragleave=${this.clearDropTarget}
          @drop=${(event: DragEvent) => this.drop(event, folder)}
        >
          <span class="folder-icon" aria-hidden="true"></span>
          ${this.renderLabel(folder, name)}
        </button>
        <button
          class="folder-grip"
          aria-label=${`${folder.name} verschieben`}
          title="Ziehen oder Pfeiltasten verwenden"
          aria-keyshortcuts="ArrowUp ArrowDown"
          ?disabled=${this.savingOrder}
          draggable=${String(!this.savingOrder)}
          @dragstart=${(event: DragEvent) => this.startFolderDrag(event, id)}
          @dragend=${this.clearFolderDrag}
          @keydown=${(event: KeyboardEvent) => this.moveWithKeyboard(event, id)}
        >
          <span aria-hidden="true"></span>
        </button>
      </div>
    `;
  }

  private renderLabel(folder: ArchiveFolder, name = folder.name) {
    const unread = folder.unreadCount.toLocaleString("de-DE");
    const total = folder.count.toLocaleString("de-DE");
    return html`
      <span class="folder-label">
        <span class="folder-name" ?data-unread=${folder.unreadCount > 0}>${name}</span>
        <span class="folder-count">
          <span class="folder-unread" ?data-unread=${folder.unreadCount > 0}>${unread}</span> / ${total}
        </span>
      </span>
    `;
  }

  private startFolderDrag(event: DragEvent, id: number) {
    if (!event.dataTransfer || this.savingOrder) {
      event.preventDefault();
      return;
    }
    this.draggedFolder = id;
    event.dataTransfer.effectAllowed = "move";
    event.dataTransfer.setData(FOLDER_DRAG_TYPE, String(id));
  }

  private highlightFolderOrder(event: DragEvent, id: number) {
    if (!event.dataTransfer?.types.includes(FOLDER_DRAG_TYPE) || this.savingOrder) {
      return;
    }
    event.preventDefault();
    event.dataTransfer.dropEffect = "move";
    this.folderPlacement = id === this.draggedFolder ? undefined : { id, after: this.isBelowMidpoint(event) };
  }

  private clearPlacementOnLeave(event: DragEvent) {
    const row = event.currentTarget as HTMLElement;
    if (!(event.relatedTarget instanceof Node) || !row.contains(event.relatedTarget)) {
      this.folderPlacement = undefined;
    }
  }

  private clearFolderDrag() {
    this.folderPlacement = undefined;
    this.draggedFolder = undefined;
  }

  private placeFolder(event: DragEvent, target: number) {
    if (!event.dataTransfer?.types.includes(FOLDER_DRAG_TYPE) || this.savingOrder) {
      return;
    }
    event.preventDefault();
    const source = Number(event.dataTransfer.getData(FOLDER_DRAG_TYPE));
    this.clearFolderDrag();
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
    return this.folders.filter((folder) => folder.type !== "trash").map((folder) => folder.id);
  }

  private requestOrder(source: number, target: number, after: boolean) {
    const ids = this.orderedIds();
    const order = reorderFolderIds(ids, source, target, after);
    if (order.some((id, index) => id !== ids[index])) {
      this.dispatchEvent(new CustomEvent("folder-order", { detail: order }));
    }
  }

  private select(folderId: number) {
    this.dispatchEvent(new CustomEvent("folder-select", { detail: folderId }));
  }

  private highlightDrop(event: DragEvent, folder: ArchiveFolder) {
    if (isMessageDrag(event)) {
      event.preventDefault();
      if (event.dataTransfer) {
        event.dataTransfer.dropEffect = "move";
      }
      this.dropTarget = folder;
    }
  }

  private clearDropTarget() {
    this.dropTarget = undefined;
  }

  private drop(event: DragEvent, folder: ArchiveFolder) {
    if (!isMessageDrag(event)) {
      return;
    }
    event.preventDefault();
    this.clearDropTarget();
    const ids = readDroppedMessages(event);
    if (ids.length === 0) return;

    this.dispatchEvent(new CustomEvent("folder-drop", { detail: { ids, folder } }));
  }
}
