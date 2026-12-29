import { LitElement, html, nothing } from "lit";
import { customElement, property, query, state } from "lit/decorators.js";
import type { ArchiveMessage, ComposeMode } from "./archive-api";
import type { SortColumn, SortDirection } from "./archive-state";
import { handleContextMenuKey, isContextMenuShortcut, showContextMenu } from "./context-menu";
import { startMessageDrag } from "./mail-drag";
import { formatMailSize } from "./mail-size";

const dateFormat = new Intl.DateTimeFormat("de-DE", { dateStyle: "medium", timeStyle: "short" });

export interface ReadChange { id: number; isRead: boolean; }
export interface ComposeRequest { id: number; mode: ComposeMode; }

export function formatMailDate(value: string | null): string {
  return value ? dateFormat.format(new Date(value)) : "–";
}

@customElement("mail-message-list")
export class MessageList extends LitElement {
  @property({ attribute: false }) accessor messages: readonly ArchiveMessage[] = [];
  @property() accessor sort: SortColumn = "receivedAt";
  @property() accessor direction: SortDirection = "desc";
  @property({ type: Boolean }) accessor canDrag = true;
  @state() private accessor selection: { id: number; trigger: HTMLElement } | undefined;
  @query(".message-menu") private accessor menu!: HTMLElement;

  protected override createRenderRoot() {
    return this;
  }

  protected override render() {
    const selected = this.messages.find(message => message.id === this.selection?.id);
    return html`
      <table class="message-table" aria-label="Nachrichten">
        <thead>
          <tr>
            ${this.sortHeader("subject", "Betreff")}
            ${this.sortHeader("sender", "Absender")}
            ${this.sortHeader("receivedAt", "Eingangsdatum")}
            ${this.sortHeader("sizeBytes", "Größe")}
          </tr>
        </thead>
        <tbody>
          ${this.messages.map(message => html`
            <tr draggable=${String(this.canDrag)}
              @contextmenu=${(event: MouseEvent) => this.openMenu(event, message.id)}
              @keydown=${(event: KeyboardEvent) => {
                if (isContextMenuShortcut(event)) void this.openMenu(event, message.id);
              }}
              @dragstart=${(event: DragEvent) => {
                if (this.canDrag) startMessageDrag(event, message.id);
              }}>
              <td>
                <button class="message-subject" ?data-unread=${!message.isRead}
                  title=${message.subject || "(Ohne Betreff)"}
                  aria-keyshortcuts="Shift+F10" aria-haspopup="menu" aria-controls="message-menu"
                  aria-expanded=${this.selection?.id === message.id}
                  @click=${() => this.emit("message-open", message.id)}>
                  ${message.isRead ? nothing : html`<span class="sr-only">Ungelesen: </span>`}
                  ${message.subject || "(Ohne Betreff)"}
                </button>
              </td>
              <td class="message-sender" title=${message.sender}>${message.sender || "–"}</td>
              <td class="message-date">
                ${message.receivedAt
                  ? html`<time datetime=${message.receivedAt}>${formatMailDate(message.receivedAt)}</time>`
                  : "–"}
              </td>
              <td class="message-size" title=${message.sizeBytes == null ? "" : `${message.sizeBytes} B`}>
                ${formatMailSize(message.sizeBytes)}
              </td>
            </tr>
          `)}
        </tbody>
      </table>
      <div class="message-menu" id="message-menu" popover="auto" role="menu" aria-label="Nachrichtenaktionen"
        @toggle=${this.onMenuToggle} @keydown=${this.onMenuKey}>
        ${selected ? html`
          <button type="button" role="menuitem" tabindex="-1"
            @click=${() => this.changeRead(selected)}>
            ${selected.isRead ? "Als ungelesen markieren" : "Als gelesen markieren"}
          </button>
          <button type="button" role="menuitem" tabindex="-1"
            @click=${() => this.compose(selected.id, "reply")}>Antworten</button>
          <button type="button" role="menuitem" tabindex="-1"
            @click=${() => this.compose(selected.id, "forward")}>Weiterleiten</button>
        ` : nothing}
      </div>
    `;
  }

  private async openMenu(event: MouseEvent | KeyboardEvent, id: number) {
    event.preventDefault();
    const row = event.currentTarget as HTMLTableRowElement;
    const trigger = row.querySelector<HTMLButtonElement>(".message-subject");
    if (!trigger) return;

    const selection = { id, trigger };
    this.selection = selection;
    await this.updateComplete;
    if (this.selection === selection && trigger.isConnected) showContextMenu(this.menu, trigger, event);
  }

  private onMenuToggle(event: ToggleEvent) {
    if (event.newState === "closed" && !this.menu.matches(":popover-open")) this.selection = undefined;
  }

  private onMenuKey(event: KeyboardEvent) {
    handleContextMenuKey(event, () => this.closeMenu());
  }

  private closeMenu() {
    this.menu.hidePopover();
    this.selection?.trigger.focus({ preventScroll: true });
    this.selection = undefined;
  }

  private changeRead(message: ArchiveMessage) {
    this.closeMenu();
    this.dispatchEvent(new CustomEvent<ReadChange>("message-read", {
      detail: { id: message.id, isRead: !message.isRead }
    }));
  }

  private compose(id: number, mode: ComposeMode) {
    this.closeMenu();
    this.dispatchEvent(new CustomEvent<ComposeRequest>("message-compose", { detail: { id, mode } }));
  }

  private sortHeader(column: SortColumn, name: string) {
    const active = this.sort === column;
    const sort = active ? (this.direction === "asc" ? "ascending" : "descending") : "none";
    return html`
      <th scope="col" aria-sort=${sort}>
        <button @click=${() => this.emit("message-sort", column)}>
          ${name}<span aria-hidden="true">${active ? (sort === "ascending" ? "↑" : "↓") : "↕"}</span>
        </button>
      </th>
    `;
  }

  private emit(name: string, detail: number | SortColumn) {
    this.dispatchEvent(new CustomEvent(name, { detail }));
  }
}
