import { LitElement, html, nothing } from "lit";
import { customElement, property, query, state } from "lit/decorators.js";
import type { ArchiveFolder, ArchiveMessageDetail } from "./archive-api";
import "./attachment-list";
import {
  backIcon,
  downloadIcon,
  folderMoveIcon,
  forwardIcon,
  refreshIcon,
  replyIcon,
  textIcon,
  trashIcon,
  viewIcon
} from "./icons";
import { formatMailSize, isLargeMailSize } from "./mail-size";
import { formatMailDate, type ComposeRequest } from "./message-list";
import { splitMessageLinks } from "./message-links";
import { PopoverMenuController } from "./popover-menu";

@customElement("mail-message-detail")
export class MessageDetail extends LitElement {
  @property({ attribute: false }) accessor detail: ArchiveMessageDetail | undefined;
  @property({ attribute: false }) accessor detailError = "";
  @property({ attribute: false }) accessor folders: readonly ArchiveFolder[] = [];
  @property({ attribute: false }) accessor movingToTrash: ReadonlySet<number> = new Set<number>();
  @state() private accessor htmlView = true;
  @state() private accessor moveMenuOpen = false;
  @query(".move-menu") private accessor moveMenu!: HTMLElement;
  private readonly moveMenuController = new PopoverMenuController(
    () => this.moveMenu,
    () => this.querySelector<HTMLElement>(".move-menu-trigger"),
    (open) => {
      this.moveMenuOpen = open;
    }
  );

  protected override createRenderRoot() {
    return this;
  }

  override disconnectedCallback() {
    this.moveMenuController.dispose();
    super.disconnectedCallback();
  }

  protected override render() {
    const detail = this.detail;
    const size = detail?.message.sizeBytes;
    const moveTargets = detail
      ? this.folders.filter((folder) => folder.type !== "trash" && folder.id !== detail.folderId)
      : [];
    return html`
      <section class="detail-card detail-view-card">
        ${
          detail
            ? html`
                <header class="message-detail-header">
                  <h2>${detail.message.subject || "(Ohne Betreff)"}</h2>
                  <details class="message-detail-meta" title="Nachrichtendetails ein- oder ausblenden">
                    <summary>
                      <span class="message-meta-summary-sender">${detail.message.sender || "–"}</span>
                      <span class="message-meta-summary-date">${formatMailDate(detail.message.receivedAt)}</span>
                      <span class="message-meta-summary-toggle">Details</span>
                    </summary>
                    <dl class="message-meta">
                      <dt>Absender</dt>
                      <dd>${detail.message.sender || "–"}</dd>
                      <dt>Empfänger</dt>
                      <dd>${detail.recipients || "–"}</dd>
                      <dt>Eingangsdatum</dt>
                      <dd>${formatMailDate(detail.message.receivedAt)}</dd>
                      <dt>Größe</dt>
                      <dd ?data-large=${isLargeMailSize(size)} title=${size == null ? nothing : `${size} B`}>
                        ${formatMailSize(size)}
                      </dd>
                      <dt>Ordner</dt>
                      <dd>${detail.folder}</dd>
                    </dl>
                  </details>
                  <div class="detail-actions">
                    <button
                      type="button"
                      class="secondary-button detail-action icon-button"
                      title="Zur Nachrichtenliste"
                      aria-label="Zur Nachrichtenliste"
                      @click=${this.closeDetail}
                    >
                      ${backIcon}
                    </button>
                    <button
                      type="button"
                      class="secondary-button detail-action icon-button"
                      title="Antworten"
                      aria-label="Antworten"
                      @click=${() => this.compose(detail.message.id, "reply")}
                    >
                      ${replyIcon}
                    </button>
                    <button
                      type="button"
                      class="secondary-button detail-action icon-button"
                      title="Weiterleiten"
                      aria-label="Weiterleiten"
                      @click=${() => this.compose(detail.message.id, "forward")}
                    >
                      ${forwardIcon}
                    </button>
                    <a
                      class="secondary-button detail-action icon-button"
                      href=${`/api/messages/${detail.message.id}/eml`}
                      title="Original als .eml laden"
                      aria-label="Original als .eml laden"
                    >
                      ${downloadIcon}
                    </a>
                    <button
                      type="button"
                      class="secondary-button detail-action icon-button"
                      ?aria-pressed=${this.htmlView}
                      title=${this.htmlView ? "Textansicht" : "Formatierte Ansicht"}
                      aria-label=${this.htmlView ? "Textansicht" : "Formatierte Ansicht"}
                      @click=${() => {
                        this.htmlView = !this.htmlView;
                      }}
                    >
                      ${this.htmlView ? textIcon : viewIcon}
                    </button>
                    <button
                      type="button"
                      class="secondary-button detail-action icon-button move-menu-trigger"
                      title="In Ordner verschieben"
                      aria-label="In Ordner verschieben"
                      aria-haspopup="menu"
                      aria-expanded=${this.moveMenuOpen}
                      aria-controls="move-menu"
                      popovertarget="move-menu"
                      ?disabled=${moveTargets.length === 0}
                    >
                      ${folderMoveIcon}
                    </button>
                    <div
                      class="move-menu"
                      id="move-menu"
                      popover="auto"
                      role="menu"
                      aria-label="In Ordner verschieben"
                      @toggle=${this.moveMenuController.handleToggle}
                      @keydown=${this.moveMenuController.handleKey}
                    >
                      ${moveTargets.map(
                        (folder) => html`
                          <button
                            type="button"
                            role="menuitem"
                            tabindex="-1"
                            @click=${() => this.moveToFolder(detail.message.id, folder)}
                          >
                            ${folder.name}
                          </button>
                        `
                      )}
                    </div>
                    ${
                      detail.folderType === "trash"
                        ? nothing
                        : html`
                            <button
                              class="secondary-button delete-button detail-action icon-button"
                              title="Löschen"
                              aria-label="Löschen"
                              ?disabled=${this.movingToTrash.has(detail.message.id)}
                              @click=${() => this.moveToTrash(detail.message.id)}
                            >
                              ${trashIcon}
                            </button>
                          `
                    }
                    ${this.renderAttachments(detail)}
                  </div>
                </header>
                <div class="message-detail-content">
                  ${
                    this.htmlView
                      ? html`
                          <iframe
                            class="message-html-frame"
                            src=${`/api/messages/${detail.message.id}/html`}
                            title="Formatierte Ansicht der Nachricht"
                            referrerpolicy="no-referrer"
                            sandbox="allow-popups allow-popups-to-escape-sandbox"
                          ></iframe>
                        `
                      : html` <div class="message-body">${this.renderBody(detail.body)}</div> `
                  }
                </div>
              `
            : html`
                <header class="message-detail-header">
                  <button
                    type="button"
                    class="secondary-button detail-action icon-button"
                    title="Zur Nachrichtenliste"
                    aria-label="Zur Nachrichtenliste"
                    @click=${this.closeDetail}
                  >
                    ${backIcon}
                  </button>
                  ${this.detailError ? html`<p role="alert">${this.detailError}</p>` : nothing}
                  ${!this.detailError ? html`<p role="status">Nachricht wird geladen …</p>` : nothing}
                </header>
              `
        }
      </section>
    `;
  }

  private closeDetail() {
    this.dispatchEvent(new CustomEvent("detail-close"));
  }

  private compose(id: number, mode: ComposeRequest["mode"]) {
    this.dispatchEvent(new CustomEvent<ComposeRequest>("message-compose", { detail: { id, mode } }));
  }

  private moveToTrash(id: number) {
    this.dispatchEvent(new CustomEvent<number>("message-trash", { detail: id }));
  }

  private moveToFolder(id: number, folder: ArchiveFolder) {
    this.moveMenuController.close();
    this.dispatchEvent(
      new CustomEvent<{ id: number; folder: ArchiveFolder }>("message-move", {
        detail: { id, folder }
      })
    );
  }

  private renderAttachments(detail: ArchiveMessageDetail) {
    const { message, attachments, attachmentsPending } = detail;
    if (attachmentsPending) {
      return html`
        <button
          type="button"
          class="secondary-button detail-action icon-button"
          title="Anhänge werden erfasst"
          aria-label="Anhänge aktualisieren"
          @click=${() => this.dispatchEvent(new CustomEvent<number>("detail-refresh", { detail: message.id }))}
        >
          ${refreshIcon}
        </button>
      `;
    }
    if (attachments.length === 0) return nothing;

    return html`
      <mail-attachment-list
        .messageId=${message.id}
        .attachments=${attachments}
        .fileTypeIconsAvailable=${detail.fileTypeIconsAvailable}
      ></mail-attachment-list>
    `;
  }

  private renderBody(body: string) {
    if (!body) {
      return "Für diese Nachricht ist kein lesbarer Text verfügbar.";
    }
    return splitMessageLinks(body).map((part) =>
      part.href
        ? html`<a
            href=${part.href}
            target=${part.href.startsWith("mailto:") ? nothing : "_blank"}
            rel="noopener noreferrer"
            >${part.text}</a
          >`
        : part.text
    );
  }
}
