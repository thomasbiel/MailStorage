import { LitElement, html, nothing, type PropertyValues } from "lit";
import { customElement, property, query, state } from "lit/decorators.js";
import type { ArchiveMessage, ComposeMode } from "./archive-api";
import type { SortColumn, SortDirection } from "./archive-state";
import { handleContextMenuKey, isContextMenuShortcut, showContextMenu } from "./context-menu";
import { startMessageDrag } from "./mail-drag";
import { formatMailSize, isLargeMailSize } from "./mail-size";

const dateFormat = new Intl.DateTimeFormat("de-DE", { dateStyle: "medium", timeStyle: "short" });

export interface ReadChange {
  ids: number[];
  isRead: boolean;
}
export interface ComposeRequest {
  id: number;
  mode: ComposeMode;
}

export function formatMailDate(value: string | null): string {
  return value ? dateFormat.format(new Date(value)) : "–";
}

@customElement("mail-message-list")
export class MessageList extends LitElement {
  @property({ attribute: false }) accessor messages: readonly ArchiveMessage[] = [];
  @property() accessor sort: SortColumn = "receivedAt";
  @property() accessor direction: SortDirection = "desc";
  @property() accessor senderLabel = "Absender";
  @property({ type: Boolean }) accessor canDrag = true;
  @state() private accessor selection: { id: number; trigger: HTMLElement } | undefined;
  @state() private accessor markedIds: ReadonlySet<number> = new Set<number>();
  @query(".message-menu") private accessor menu!: HTMLElement;

  protected override createRenderRoot() {
    return this;
  }

  protected override willUpdate(changed: PropertyValues<this>) {
    if (!changed.has("messages") || this.markedIds.size === 0) return;

    this.markedIds = new Set(
      this.messages.filter((message) => this.markedIds.has(message.id)).map((message) => message.id)
    );
  }

  protected override render() {
    const selected = this.messages.find((message) => message.id === this.selection?.id);
    const allMarked = this.messages.length > 0 && this.markedIds.size === this.messages.length;
    const readTargets = selected ? this.getActionTargets(selected) : [];
    const markAsRead = readTargets.some((message) => !message.isRead);
    return html`
      <table class="message-table" aria-label="Nachrichten">
        <thead>
          <tr>
            <th scope="col" class="message-selection" @click=${this.toggleAll}>
              <input
                type="checkbox"
                aria-label="Alle sichtbaren Mails auswählen"
                title="Alle sichtbaren Mails auswählen"
                .checked=${allMarked}
                .indeterminate=${this.markedIds.size > 0 && !allMarked}
                @click=${(event: MouseEvent) => event.stopPropagation()}
                @change=${this.toggleAll}
              />
            </th>
            ${this.sortHeader("subject", "Betreff")} ${this.sortHeader("sender", this.senderLabel)}
            ${this.sortHeader("receivedAt", "Eingangsdatum")} ${this.sortHeader("hasAttachments", "Anhänge")}
            ${this.sortHeader("sizeBytes", "Größe")}
          </tr>
        </thead>
        <tbody>
          ${this.messages.map(
            (message) => html`
              <tr
                draggable=${String(this.canDrag)}
                ?data-marked=${this.markedIds.has(message.id)}
                @click=${(event: MouseEvent) => this.openRow(event, message.id)}
                @contextmenu=${(event: MouseEvent) => this.openMenu(event, message.id)}
                @keydown=${(event: KeyboardEvent) => {
                  if (isContextMenuShortcut(event)) void this.openMenu(event, message.id);
                }}
                @dragstart=${(event: DragEvent) => {
                  if (this.canDrag)
                    startMessageDrag(
                      event,
                      this.getActionTargets(message).map((target) => target.id)
                    );
                }}
              >
                <td class="message-selection">
                  <input
                    type="checkbox"
                    aria-label=${`Mail auswählen: ${message.subject || "(Ohne Betreff)"}`}
                    .checked=${this.markedIds.has(message.id)}
                    @click=${(event: MouseEvent) => event.stopPropagation()}
                    @change=${() => this.toggleMarked(message.id)}
                  />
                </td>
                <td>
                  <button
                    class="message-subject"
                    ?data-unread=${!message.isRead}
                    title=${message.subject || "(Ohne Betreff)"}
                    aria-keyshortcuts="Shift+F10"
                    aria-haspopup="menu"
                    aria-controls="message-menu"
                    aria-expanded=${this.selection?.id === message.id}
                  >
                    ${message.isRead ? nothing : html`<span class="sr-only">Ungelesen: </span>`}
                    ${message.subject || "(Ohne Betreff)"}
                  </button>
                </td>
                <td class="message-sender" title=${message.sender}>${message.sender || "–"}</td>
                <td class="message-date">
                  ${
                    message.receivedAt
                      ? html`<time datetime=${message.receivedAt}>${formatMailDate(message.receivedAt)}</time>`
                      : "–"
                  }
                </td>
                <td class="message-attachment-column">
                  ${
                    message.hasAttachments
                      ? html`
                          <span
                            class="message-attachment-icon"
                            role="img"
                            aria-label="Anhänge vorhanden"
                            title="Anhänge vorhanden"
                          ></span>
                        `
                      : nothing
                  }
                </td>
                <td
                  class="message-size"
                  ?data-large=${isLargeMailSize(message.sizeBytes)}
                  title=${message.sizeBytes == null ? "" : `${message.sizeBytes} B`}
                >
                  ${formatMailSize(message.sizeBytes)}
                </td>
              </tr>
            `
          )}
        </tbody>
      </table>
      <div
        class="message-menu"
        id="message-menu"
        popover="auto"
        role="menu"
        aria-label="Nachrichtenaktionen"
        @toggle=${this.onMenuToggle}
        @keydown=${this.onMenuKey}
      >
        ${
          selected
            ? html`
                <button
                  type="button"
                  role="menuitem"
                  tabindex="-1"
                  @click=${() => this.changeRead(readTargets, markAsRead)}
                >
                  ${markAsRead ? "Als gelesen markieren" : "Als ungelesen markieren"}
                </button>
                <button type="button" role="menuitem" tabindex="-1" @click=${() => this.compose(selected.id, "reply")}>
                  Antworten
                </button>
                <button
                  type="button"
                  role="menuitem"
                  tabindex="-1"
                  @click=${() => this.compose(selected.id, "forward")}
                >
                  Weiterleiten
                </button>
                <button type="button" role="menuitem" tabindex="-1" @click=${() => this.createRule(selected.id)}>
                  Regel erzeugen
                </button>
              `
            : nothing
        }
      </div>
    `;
  }

  private openRow(event: MouseEvent, id: number) {
    const target = event.target;
    if (target instanceof Element && target.closest("input, a, select, label")) {
      return;
    }

    this.emit("message-open", id);
  }

  private toggleAll() {
    this.markedIds =
      this.markedIds.size === this.messages.length ? new Set() : new Set(this.messages.map((message) => message.id));
  }

  private toggleMarked(id: number) {
    const marked = new Set(this.markedIds);
    if (!marked.delete(id)) marked.add(id);

    this.markedIds = marked;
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

  private getActionTargets(message: ArchiveMessage): readonly ArchiveMessage[] {
    return this.markedIds.has(message.id)
      ? this.messages.filter((candidate) => this.markedIds.has(candidate.id))
      : [message];
  }

  private changeRead(messages: readonly ArchiveMessage[], isRead: boolean) {
    this.closeMenu();
    this.dispatchEvent(
      new CustomEvent<ReadChange>("message-read", {
        detail: { ids: messages.map((message) => message.id), isRead }
      })
    );
  }

  private compose(id: number, mode: ComposeMode) {
    this.closeMenu();
    this.dispatchEvent(new CustomEvent<ComposeRequest>("message-compose", { detail: { id, mode } }));
  }

  private createRule(id: number) {
    this.closeMenu();
    this.emit("message-create-rule", id);
  }

  private sortHeader(column: SortColumn, name: string) {
    const active = this.sort === column;
    const sort = active ? (this.direction === "asc" ? "ascending" : "descending") : "none";
    return html`
      <th scope="col" aria-sort=${sort} class=${column === "hasAttachments" ? "message-attachment-column" : ""}>
        <button
          aria-label=${name}
          title=${column === "hasAttachments" ? name : nothing}
          @click=${() => this.emit("message-sort", column)}
        >
          ${column === "hasAttachments" ? html`<i class="message-attachment-icon" aria-hidden="true"></i>` : name}
          <span aria-hidden="true">${active ? (sort === "ascending" ? "↑" : "↓") : "↕"}</span>
        </button>
      </th>
    `;
  }

  private emit(name: string, detail: number | SortColumn) {
    this.dispatchEvent(new CustomEvent(name, { detail }));
  }
}
