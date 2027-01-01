import { LitElement, html, nothing } from "lit";
import { customElement, query, state } from "lit/decorators.js";
import {
  archiveApi,
  type ArchiveAccount,
  type ArchiveFolder,
  type ArchiveMessageDetail,
  type ArchivePage,
  type ComposeDraft,
  type ComposeInput,
  type ComposeMode,
  type MailRule
} from "./archive-api";
import {
  changeSort, INBOX_SELECTION, MAX_SEARCH_LENGTH, readArchiveState, writeArchiveState, type ArchiveState, type SortColumn
} from "./archive-state";
import "./folder-list";
import "./folder-manager";
import "./rule-manager";
import "./account-manager";
import "./attachment-list";
import "./emoji-picker";
import type { EmojiPicker } from "./emoji-picker";
import type { FolderChange } from "./folder-manager";
import { dismissOnOutsideClick, handleContextMenuKey, showContextMenu } from "./context-menu";
import {
  backIcon, downloadIcon, folderMoveIcon, forwardIcon, refreshIcon, replyIcon, textIcon, trashIcon, viewIcon
} from "./icons";
import { formatMailSize, isLargeMailSize } from "./mail-size";
import { DEFAULT_PAGE_SIZE, fitMessagePage } from "./mail-paging";
import { splitMessageLinks } from "./message-links";
import { formatMailDate, type ComposeRequest, type ReadChange } from "./message-list";
import { readFileAsBase64, validateComposeFiles } from "./compose-files";
import "./archive.css";

const SEARCH_DELAY_MS = 220;
const NOTICE_DURATION_MS = 5000;
const numberFormat = new Intl.NumberFormat("de-DE");

type ActiveComposition = { id: number; mode: ComposeMode } | { mode: "new" };

interface PendingAttachment {
  id: number;
  name: string;
  size: number;
  contentBase64: string;
}

@customElement("mailstorage-app")
export class ArchiveApp extends LitElement {
  @state() private accessor selection = readArchiveState(new URLSearchParams(location.search));
  @state() private accessor folders: ArchiveFolder[] = [];
  @state() private accessor page: ArchivePage | undefined;
  @state() private accessor pageSize = DEFAULT_PAGE_SIZE;
  @state() private accessor detail: ArchiveMessageDetail | undefined;
  @state() private accessor activeId: number | undefined;
  @state() private accessor error = "";
  @state() private accessor detailError = "";
  @state() private accessor notice = "";
  @state() private accessor showFolders = false;
  @state() private accessor movingToTrash = new Set<number>();
  @state() private accessor detailHtmlView = true;
  @state() private accessor moveMenuOpen = false;
  @state() private accessor managingFolders = false;
  @state() private accessor managingRules = false;
  @state() private accessor managingAccounts = false;
  @state() private accessor ruleSourceId: number | undefined;
  @state() private accessor rules: MailRule[] = [];
  @state() private accessor accounts: ArchiveAccount[] = [];
  @state() private accessor savingFolderOrder = false;
  @state() private accessor composition: ActiveComposition | undefined;
  @state() private accessor draft: ComposeDraft | undefined;
  @state() private accessor composeError = "";
  @state() private accessor sending = false;
  @state() private accessor pendingAttachments: PendingAttachment[] = [];
  @state() private accessor draggingAttachments = false;
  @state() private accessor confirmingComposeCancel = false;
  @state() private accessor showCc = false;
  @state() private accessor showBcc = false;
  @query(".compose-cancel-dialog") private accessor composeCancelDialog!: HTMLDialogElement;
  @query("mail-emoji-picker") private accessor emojiPicker!: EmojiPicker;
  @query(".move-menu") private accessor moveMenu!: HTMLElement;
  private foldersRequest?: AbortController;
  private dismissMoveMenu?: () => void;
  private listRequest?: AbortController;
  private detailRequest?: AbortController;
  private composeRequest?: AbortController;
  private events?: EventSource;
  private nextAttachmentId = 0;
  private emojiInput?: HTMLInputElement | HTMLTextAreaElement;
  private emojiStart = 0;
  private emojiEnd = 0;
  private searchTimer?: number;
  private noticeTimer?: number;
  private movingMessages = false;
  private listCard: HTMLElement | null = null;
  private fitFrame?: number;
  private readonly listResize = new ResizeObserver(() => this.schedulePageFit());

  protected override createRenderRoot() {
    return this;
  }

  override connectedCallback() {
    super.connectedCallback();
    window.addEventListener("popstate", this.restoreSelection);
    void this.refreshFolders();
    void this.loadMessages();
    this.connectEvents();
  }

  override disconnectedCallback() {
    super.disconnectedCallback();
    window.removeEventListener("popstate", this.restoreSelection);
    this.events?.close();
    this.events = undefined;
    this.dismissMoveMenu?.();
    this.dismissMoveMenu = undefined;
    window.clearTimeout(this.searchTimer);
    window.clearTimeout(this.noticeTimer);
    this.foldersRequest?.abort();
    this.listRequest?.abort();
    this.detailRequest?.abort();
    this.composeRequest?.abort();
    this.listResize.disconnect();
    this.listCard = null;
    if (this.fitFrame !== undefined) cancelAnimationFrame(this.fitFrame);
    this.fitFrame = undefined;
  }

  protected override updated() {
    const card = this.querySelector<HTMLElement>(".list-card");
    if (card !== this.listCard) {
      this.listResize.disconnect();
      this.listCard = card;
      if (card) {
        this.listResize.observe(card);
        const header = card.querySelector("thead");
        if (header) this.listResize.observe(header);
      }
    }
    if (card) this.schedulePageFit();
  }

  protected override render() {
    return html`
      <header class="app-bar">
        <a class="brand" href="/" aria-label="MailStorage Startseite">
          <span class="brand-icon" aria-hidden="true"></span>MailStorage
        </a>
        <div class="app-bar-tools">
          <form class="search-form" role="search" @submit=${this.submitSearch}>
            <label class="sr-only" for="archive-search">Archiv durchsuchen</label>
            <span class="search-icon" aria-hidden="true"></span>
            <input id="archive-search" type="search" maxlength=${MAX_SEARCH_LENGTH}
              placeholder="Text in Mails suchen" .value=${this.selection.search} @input=${this.changeSearch}>
          </form>
          <button type="button" class="secondary-button new-mail-button" @click=${this.openNewCompose}>
            Neue E-Mail schreiben
          </button>
        </div>
      </header>
      <div class="workspace">
        <aside id="archive-folders" class="sidebar ${this.showFolders ? "sidebar-open" : ""}">
          <mail-folder-list .folders=${this.folders} .selectedId=${this.selectedFolder?.id}
            .managing=${this.managingFolders}
            .managingRules=${this.managingRules} .managingAccounts=${this.managingAccounts}
            .savingOrder=${this.savingFolderOrder}
            @folder-select=${this.selectFolder}
            @folder-drop=${this.dropFolder}
            @folder-manage=${this.openFolderManager} @rule-manage=${() => this.openRuleManager()}
            @account-manage=${this.openAccountManager}
            @folder-order=${this.saveFolderOrder}>
          </mail-folder-list>
        </aside>
        <main class="content ${this.activeId === undefined && !this.managingFolders && !this.managingRules
          && !this.managingAccounts && !this.composition ? "list-content" : ""}
          ${this.managingFolders || this.managingRules || this.managingAccounts ? "settings-content" : ""}"
          aria-label=${this.managingFolders ? "Ordnerverwaltung"
            : this.managingRules ? "Regel-Verwaltung"
              : this.managingAccounts ? "Kontenverwaltung" : "Nachrichten"}>
          <div class="list-toolbar">
            <button class="folders-toggle secondary-button" aria-controls="archive-folders"
              aria-expanded=${this.showFolders} aria-label="Ordner anzeigen"
              @click=${() => { this.showFolders = !this.showFolders; }}>Ordner</button>
          </div>
          ${this.managingFolders ? this.renderFolderManager()
            : this.managingRules ? this.renderRuleManager()
              : this.managingAccounts ? this.renderAccountManager()
                : this.composition ? this.renderCompose()
                  : this.activeId === undefined ? this.renderList() : this.renderDetail()}
        </main>
      </div>
      ${this.notice ? html`<p class="notice" role="status">${this.notice}</p>` : nothing}
      <dialog class="compose-cancel-dialog" aria-labelledby="compose-cancel-title"
        @close=${this.onComposeCancelDialogClose}>
        ${this.confirmingComposeCancel ? html`
          <h2 id="compose-cancel-title">Entwurf verwerfen?</h2>
          <p>Änderungen am Entwurf gehen verloren.</p>
          <div class="detail-actions">
            <button type="button" class="secondary-button delete-button"
              @click=${this.confirmCancelCompose}>Verwerfen</button>
            <button type="button" class="secondary-button cancel-dismiss"
              @click=${this.dismissCancelCompose}>Weiter bearbeiten</button>
          </div>
        ` : nothing}
      </dialog>
    `;
  }

  private connectEvents() {
    this.events?.close();
    const events = new EventSource("/api/events");
    events.addEventListener("messages-changed", this.messagesChanged);
    this.events = events;
  }

  private readonly messagesChanged = () => {
    void this.refreshFolders();
    void this.loadMessages();
  };

  private showNotice(message = "") {
    window.clearTimeout(this.noticeTimer);
    this.notice = message;
    this.noticeTimer = message && this.isConnected
      ? window.setTimeout(() => this.showNotice(), NOTICE_DURATION_MS)
      : undefined;
  }

  private renderFolderManager() {
    return html`
      <section class="detail-card manager-card settings-card">
        <mail-folder-manager .folders=${this.folders} @folders-change=${this.foldersChanged}></mail-folder-manager>
      </section>
    `;
  }

  private renderRuleManager() {
    return html`
      <section class="detail-card manager-card settings-card">
        <mail-rule-manager .rules=${this.rules} .folders=${this.folders} .accounts=${this.accounts}
          .sourceMessageId=${this.ruleSourceId} @rule-source-clear=${this.clearRuleSource}
          @rules-change=${this.rulesChanged} @rule-executed=${this.ruleExecuted}></mail-rule-manager>
      </section>
    `;
  }

  private renderAccountManager() {
    return html`
      <section class="detail-card manager-card settings-card">
        <mail-account-manager .accounts=${this.accounts}
          @accounts-change=${this.accountsChanged} @account-tested=${this.accountTested}></mail-account-manager>
      </section>
    `;
  }

  private renderList() {
    if (this.error) {
      return html`<p class="empty-state" role="alert">${this.error}</p>`;
    }
    if (!this.page) {
      return html`<p class="empty-state" role="status">Nachrichten werden geladen …</p>`;
    }
    if (this.page.total === 0) {
      return html`<p class="empty-state">${this.selectedFolder?.type === "trash" && !this.selection.search.trim()
        ? "Der Papierkorb ist leer."
        : "Keine passenden Nachrichten gefunden."}</p>`;
    }

    const page = this.page;
    const offset = this.selection.offset;
    return html`
      <section class="list-card">
        <mail-message-list .messages=${page.messages.slice(0, this.pageSize)} .sort=${this.selection.sort}
          .direction=${this.selection.direction}
          .senderLabel=${this.selectedFolder?.type === "sent" ? "Empfänger" : "Absender"}
          @message-sort=${this.selectSort} @message-open=${this.openMessage}
          @message-read=${this.changeRead} @message-compose=${this.openCompose}
          @message-create-rule=${(event: CustomEvent<number>) => this.openRuleManager(event.detail)}>
        </mail-message-list>
        ${page.total > this.pageSize || offset > 0 ? html`
          <div class="pagination" aria-label="Ergebnisseiten">
            <span>${numberFormat.format(offset + 1)}–${numberFormat.format(offset + Math.min(page.messages.length, this.pageSize))}
              von ${numberFormat.format(page.total)}</span>
            <div class="pagination-buttons">
              <button class="secondary-button" ?disabled=${offset === 0}
                @click=${() => this.changePage(-this.pageSize)}>Zurück</button>
              <button class="secondary-button" ?disabled=${offset + this.pageSize >= page.total}
                @click=${() => this.changePage(this.pageSize)}>Weiter</button>
            </div>
          </div>
        ` : nothing}
      </section>
    `;
  }

  private schedulePageFit() {
    if (this.fitFrame !== undefined) return;

    this.fitFrame = requestAnimationFrame(() => {
      this.fitFrame = undefined;
      this.fitPage();
    });
  }

  private fitPage() {
    const card = this.listCard;
    const header = card?.querySelector("thead");
    if (!card || !header || !this.page) return;

    const style = getComputedStyle(card);
    const rowHeight = parseFloat(style.getPropertyValue("--mail-row-height"));
    const paginationHeight = parseFloat(style.getPropertyValue("--mail-pagination-height"));
    const availableHeight = card.getBoundingClientRect().height - header.getBoundingClientRect().height
      - parseFloat(style.borderTopWidth) - parseFloat(style.borderBottomWidth);
    const pageSize = fitMessagePage(availableHeight, rowHeight, paginationHeight, this.page.total);
    if (this.pageSize === pageSize) return;

    this.pageSize = pageSize;
    const offset = Math.floor(this.selection.offset / pageSize) * pageSize;
    if (offset !== this.selection.offset) {
      this.changeSelection({ ...this.selection, offset });
    } else {
      void this.loadMessages();
    }
  }

  private renderCompose() {
    const draft = this.draft;
    const title = this.composition?.mode === "new"
      ? "Neue E-Mail"
      : this.composition?.mode === "reply" ? "Antworten" : "Weiterleiten";
    return html`
      <section class="detail-card detail-view-card">
        <header class="message-detail-header compose-header">
          <h2>${title}</h2>
          ${this.composeError ? html`<p role="alert">${this.composeError}</p>` : nothing}
        </header>
        ${draft ? html`
          <div class="message-detail-content">
          <form class="compose-form" @submit=${this.sendCompose}>
            <label for="compose-to">An</label>
            <input id="compose-to" name="to" .value=${draft.to ?? ""} required ?disabled=${this.sending}>
            <div class="compose-address-actions">
              ${!this.showCc ? html`
                <button type="button" class="secondary-button compose-add-address" ?disabled=${this.sending}
                  @click=${this.addCcField}>Cc hinzufügen</button>
              ` : nothing}
              ${!this.showBcc ? html`
                <button type="button" class="secondary-button compose-add-address" ?disabled=${this.sending}
                  @click=${this.addBccField}>Bcc hinzufügen</button>
              ` : nothing}
              ${this.showCc ? html`
                <button type="button" class="secondary-button delete-button compose-add-address" ?disabled=${this.sending}
                  @click=${this.removeCcField}>Cc entfernen</button>
              ` : nothing}
              ${this.showBcc ? html`
                <button type="button" class="secondary-button delete-button compose-add-address" ?disabled=${this.sending}
                  @click=${this.removeBccField}>Bcc entfernen</button>
              ` : nothing}
            </div>
            ${this.showCc ? html`
              <label for="compose-cc">Cc</label>
              <input id="compose-cc" name="cc" .value=${draft.cc ?? ""} ?disabled=${this.sending}>
            ` : nothing}
            ${this.showBcc ? html`
              <label for="compose-bcc">Bcc</label>
              <input id="compose-bcc" name="bcc" .value=${draft.bcc ?? ""} ?disabled=${this.sending}>
            ` : nothing}
            <label for="compose-subject">Betreff</label>
            <input id="compose-subject" name="subject" .value=${draft.subject} ?disabled=${this.sending}
              @focus=${this.rememberEmojiTarget} @blur=${this.rememberEmojiTarget} @click=${this.rememberEmojiTarget}
              @keyup=${this.rememberEmojiTarget} @select=${this.rememberEmojiTarget} @input=${this.rememberEmojiTarget}>
            <div class="compose-emoji-toolbar">
              <button type="button" class="secondary-button" aria-label="Emoji auswählen"
                ?disabled=${this.sending} @click=${this.openEmojiPicker}>😊 Emoji</button>
            </div>
            <label for="compose-body">Nachricht</label>
            <textarea id="compose-body" name="body" rows="12" .value=${draft.body} ?disabled=${this.sending}
              @focus=${this.rememberEmojiTarget} @blur=${this.rememberEmojiTarget} @click=${this.rememberEmojiTarget}
              @keyup=${this.rememberEmojiTarget} @select=${this.rememberEmojiTarget} @input=${this.rememberEmojiTarget}></textarea>
            ${this.renderComposeAttachments(draft)}
            ${!draft.canSend ? html`<p>Der Mailversand ist noch nicht eingerichtet.</p>` : nothing}
            <div class="detail-actions">
              <button type="submit" class="secondary-button" ?disabled=${this.sending || !draft.canSend}>Senden</button>
              <button type="button" class="secondary-button" ?disabled=${this.sending}
                @click=${this.requestCancelCompose}>Abbrechen</button>
            </div>
          </form>
          <mail-emoji-picker @emoji-select=${this.insertEmoji}></mail-emoji-picker>
          </div>
        ` : !this.composeError ? html`
          <div class="message-detail-content"><p role="status">Entwurf wird vorbereitet …</p></div>
        ` : nothing}
      </section>
    `;
  }

  private renderComposeAttachments(draft: ComposeDraft) {
    return html`
      <section class="compose-attachments ${this.draggingAttachments ? "drag-over" : ""}" aria-label="Anhänge"
        @dragover=${this.dragOverComposeAttachments} @dragleave=${this.leaveComposeAttachments}
        @drop=${this.dropComposeAttachments}>
        <div class="compose-dropzone">
          <span>Anhänge hierher ziehen</span>
          <label class="secondary-button compose-file-label">
            Dateien auswählen
            <input type="file" multiple aria-label="Dateien als Anhang auswählen" ?disabled=${this.sending}
              @change=${this.selectComposeFiles}>
          </label>
        </div>
        ${draft.attachments.length || this.pendingAttachments.length ? html`
          <ul class="compose-attachment-list">
            ${draft.attachments.map(file => html`
              <li class="compose-attachment">
                <span class="compose-attachment-name">${file.name}</span>
                <span class="compose-attachment-meta">aus Original</span>
              </li>
            `)}
            ${this.pendingAttachments.map(file => html`
              <li class="compose-attachment">
                <span class="compose-attachment-name">${file.name}</span>
                <span class="compose-attachment-meta">${formatMailSize(file.size)}</span>
                <button type="button" class="secondary-button delete-button" ?disabled=${this.sending}
                  aria-label=${`Anhang ${file.name} entfernen`}
                  @click=${() => this.removePendingAttachment(file.id)}>Entfernen</button>
              </li>
            `)}
          </ul>
        ` : nothing}
      </section>
    `;
  }

  private openCompose(event: CustomEvent<ComposeRequest>) {
    void this.composeFromMessage(event.detail.id, event.detail.mode);
  }

  private async composeFromMessage(id: number, mode: ComposeMode) {
    this.closeCompose();
    this.showNotice();
    await this.startCompose({ id, mode });
  }

  private async openNewCompose() {
    this.closeCompose();
    this.showNotice();
    this.showFolders = false;
    this.managingFolders = false;
    this.managingRules = false;
    this.closeDetail();
    await this.startCompose({ mode: "new" });
  }

  private async startCompose(composition: ActiveComposition) {
    this.composition = composition;
    const request = new AbortController();
    this.composeRequest = request;
    try {
      const draft = composition.mode === "new"
        ? await archiveApi.composeNewDraft(request.signal)
        : await archiveApi.composeDraft(composition.id, composition.mode, request.signal);
      if (request.signal.aborted) return;

      this.draft = draft;
      this.pendingAttachments = [];
      this.showCc = Boolean(draft.cc?.trim());
      this.showBcc = Boolean(draft.bcc?.trim());
      this.emojiInput = undefined;
      this.emojiStart = 0;
      this.emojiEnd = 0;
      await this.updateComplete;
      if (!request.signal.aborted) {
        const field = draft.to ? "#compose-body" : "#compose-to";
        const input = this.querySelector<HTMLInputElement | HTMLTextAreaElement>(field);
        input?.focus();
        input?.setSelectionRange(0, 0);
      }
    } catch {
      if (!request.signal.aborted) this.composeError = "Der Entwurf konnte nicht vorbereitet werden.";
    }
  }

  private closeCompose() {
    this.composeRequest?.abort();
    this.composition = undefined;
    this.draft = undefined;
    this.composeError = "";
    this.pendingAttachments = [];
    this.draggingAttachments = false;
    this.showCc = false;
    this.showBcc = false;
    this.emojiInput = undefined;
    this.emojiStart = 0;
    this.emojiEnd = 0;
    this.emojiPicker?.close();
    this.closeComposeCancelDialog();
  }

  private rememberEmojiTarget(event: Event) {
    const input = event.currentTarget as HTMLInputElement | HTMLTextAreaElement;
    this.emojiInput = input;
    this.emojiStart = input.selectionStart ?? input.value.length;
    this.emojiEnd = input.selectionEnd ?? this.emojiStart;
  }

  private openEmojiPicker(event: MouseEvent) {
    const fallback = this.querySelector<HTMLTextAreaElement>("#compose-body");
    const input = this.emojiInput?.isConnected ? this.emojiInput : fallback;
    if (input) {
      this.emojiInput = input;
      if (document.activeElement === input) {
        this.emojiStart = input.selectionStart ?? input.value.length;
        this.emojiEnd = input.selectionEnd ?? this.emojiStart;
      }
    }

    this.emojiPicker.open(event.currentTarget as HTMLElement);
  }

  private insertEmoji(event: CustomEvent<string>) {
    const input = this.emojiInput?.isConnected
      ? this.emojiInput
      : this.querySelector<HTMLTextAreaElement>("#compose-body");
    if (!input) return;

    const value = input.value;
    const start = Math.max(0, Math.min(this.emojiStart, value.length));
    const end = Math.max(start, Math.min(this.emojiEnd, value.length));
    input.value = value.slice(0, start) + event.detail + value.slice(end);
    const caret = start + event.detail.length;
    input.focus();
    input.setSelectionRange(caret, caret);
    this.emojiInput = input;
    this.emojiStart = caret;
    this.emojiEnd = caret;
  }

  private async addCcField() {
    this.showCc = true;
    await this.updateComplete;
    this.querySelector<HTMLInputElement>("#compose-cc")?.focus();
  }

  private async addBccField() {
    this.showBcc = true;
    await this.updateComplete;
    this.querySelector<HTMLInputElement>("#compose-bcc")?.focus();
  }

  private removeCcField() {
    this.showCc = false;
  }

  private removeBccField() {
    this.showBcc = false;
  }

  private dragOverComposeAttachments(event: DragEvent) {
    if (!event.dataTransfer?.types.includes("Files") || this.sending) return;
    event.preventDefault();
    event.dataTransfer.dropEffect = "copy";
    this.draggingAttachments = true;
  }

  private leaveComposeAttachments(event: DragEvent) {
    const zone = event.currentTarget as HTMLElement;
    if (!(event.relatedTarget instanceof Node) || !zone.contains(event.relatedTarget)) {
      this.draggingAttachments = false;
    }
  }

  private dropComposeAttachments(event: DragEvent) {
    if (!event.dataTransfer?.files.length || this.sending) return;
    event.preventDefault();
    this.draggingAttachments = false;
    void this.addComposeFiles(event.dataTransfer.files);
  }

  private selectComposeFiles(event: Event) {
    const input = event.currentTarget as HTMLInputElement;
    if (input.files?.length) void this.addComposeFiles(input.files);
    input.value = "";
  }

  private async addComposeFiles(files: FileList | readonly File[]) {
    if (this.sending) return;
    const list = Array.from(files);
    const existingBytes = this.pendingAttachments.reduce((sum, file) => sum + file.size, 0);
    const validationError = validateComposeFiles(list, this.pendingAttachments.length, existingBytes);
    if (validationError) {
      this.composeError = validationError;
      return;
    }

    this.composeError = "";
    try {
      const additions: PendingAttachment[] = [];
      for (const file of list) {
        additions.push({
          id: ++this.nextAttachmentId,
          name: file.name,
          size: file.size,
          contentBase64: await readFileAsBase64(file)
        });
      }

      this.pendingAttachments = [...this.pendingAttachments, ...additions];
    } catch (error) {
      this.composeError = error instanceof Error ? error.message : "Die Anhänge konnten nicht hinzugefügt werden.";
    }
  }

  private removePendingAttachment(id: number) {
    this.pendingAttachments = this.pendingAttachments.filter(file => file.id !== id);
  }

  private async requestCancelCompose() {
    if (!this.composition || this.sending) return;
    this.confirmingComposeCancel = true;
    await this.updateComplete;
    if (!this.composeCancelDialog.open) this.composeCancelDialog.showModal();
    this.querySelector<HTMLButtonElement>(".compose-cancel-dialog .cancel-dismiss")?.focus();
  }

  private confirmCancelCompose() {
    this.closeComposeCancelDialog();
    this.closeCompose();
  }

  private dismissCancelCompose() {
    this.closeComposeCancelDialog();
  }

  private closeComposeCancelDialog() {
    if (this.composeCancelDialog?.open) {
      this.composeCancelDialog.close();
    } else {
      this.confirmingComposeCancel = false;
    }
  }

  private onComposeCancelDialogClose() {
    this.confirmingComposeCancel = false;
  }

  private async sendCompose(event: SubmitEvent) {
    event.preventDefault();
    const composition = this.composition;
    if (!composition || this.sending || !this.draft?.canSend) return;

    const fields = new FormData(event.currentTarget as HTMLFormElement);
    const input: ComposeInput = {
      to: String(fields.get("to") ?? ""),
      cc: String(fields.get("cc") ?? ""),
      bcc: String(fields.get("bcc") ?? ""),
      subject: String(fields.get("subject") ?? ""),
      body: String(fields.get("body") ?? ""),
      attachments: this.pendingAttachments.map(file => ({
        name: file.name,
        contentBase64: file.contentBase64
      }))
    };
    this.sending = true;
    this.composeError = "";
    try {
      if (composition.mode === "new") {
        await archiveApi.sendNewMessage(input);
      } else {
        await archiveApi.sendMessage(composition.id, composition.mode, input);
      }
      if (this.composition === composition) this.closeCompose();
      this.showNotice("Mail gesendet.");
      void this.refreshFolders();
      void this.loadMessages();
    } catch (error) {
      const text = error instanceof Error ? error.message : "Die Mail konnte nicht gesendet werden.";
      if (this.composition === composition) this.composeError = text;
      else this.showNotice(text);
    } finally {
      this.sending = false;
    }
  }

  private renderDetail() {
    const detail = this.detail;
    const size = detail?.message.sizeBytes;
    const moveTargets = detail
      ? this.folders.filter(folder => folder.type !== "trash" && folder.id !== detail.folderId)
      : [];
    return html`
      <section class="detail-card detail-view-card">
        ${detail ? html`
          <header class="message-detail-header">
            <h2>${detail.message.subject || "(Ohne Betreff)"}</h2>
            <details class="message-detail-meta" title="Nachrichtendetails ein- oder ausblenden">
              <summary>
                <span class="message-meta-summary-sender">${detail.message.sender || "–"}</span>
                <span class="message-meta-summary-date">${formatMailDate(detail.message.receivedAt)}</span>
                <span class="message-meta-summary-toggle">Details</span>
              </summary>
              <dl class="message-meta">
                <dt>Absender</dt><dd>${detail.message.sender || "–"}</dd>
                <dt>Empfänger</dt><dd>${detail.recipients || "–"}</dd>
                <dt>Eingangsdatum</dt><dd>${formatMailDate(detail.message.receivedAt)}</dd>
                <dt>Größe</dt><dd ?data-large=${isLargeMailSize(size)}
                  title=${size == null ? nothing : `${size} B`}>${formatMailSize(size)}</dd>
                <dt>Ordner</dt><dd>${detail.folder}</dd>
              </dl>
            </details>
            <div class="detail-actions">
              <button type="button" class="secondary-button detail-action icon-button"
                title="Zur Nachrichtenliste" aria-label="Zur Nachrichtenliste" @click=${this.closeDetail}>
                ${backIcon}
              </button>
              <button type="button" class="secondary-button detail-action icon-button"
                title="Antworten" aria-label="Antworten"
                @click=${() => this.composeFromMessage(detail.message.id, "reply")}>
                ${replyIcon}
              </button>
              <button type="button" class="secondary-button detail-action icon-button"
                title="Weiterleiten" aria-label="Weiterleiten"
                @click=${() => this.composeFromMessage(detail.message.id, "forward")}>
                ${forwardIcon}
              </button>
              <a class="secondary-button detail-action icon-button" href=${`/api/messages/${detail.message.id}/eml`}
                title="Original als .eml laden" aria-label="Original als .eml laden">
                ${downloadIcon}
              </a>
              <button type="button" class="secondary-button detail-action icon-button" ?aria-pressed=${this.detailHtmlView}
                title=${this.detailHtmlView ? "Textansicht" : "Formatierte Ansicht"}
                aria-label=${this.detailHtmlView ? "Textansicht" : "Formatierte Ansicht"}
                @click=${() => { this.detailHtmlView = !this.detailHtmlView; }}>
                ${this.detailHtmlView ? textIcon : viewIcon}
              </button>
              ${this.renderAttachments(detail)}
              <button type="button" class="secondary-button detail-action icon-button move-menu-trigger"
                title="In Ordner verschieben" aria-label="In Ordner verschieben" aria-haspopup="menu"
                aria-expanded=${this.moveMenuOpen} aria-controls="move-menu" popovertarget="move-menu"
                ?disabled=${moveTargets.length === 0}>
                ${folderMoveIcon}
              </button>
              <div class="move-menu" id="move-menu" popover="auto" role="menu" aria-label="In Ordner verschieben"
                @toggle=${this.onMoveMenuToggle} @keydown=${this.onMoveMenuKey}>
                ${moveTargets.map(folder => html`
                  <button type="button" role="menuitem" tabindex="-1"
                    @click=${() => this.moveFromMenu(folder)}>${folder.name}</button>
                `)}
              </div>
              ${detail.folderType === "trash" ? nothing : html`
                <button class="secondary-button delete-button detail-action icon-button" title="Löschen"
                  aria-label="Löschen" ?disabled=${this.movingToTrash.has(detail.message.id)}
                  @click=${() => this.moveToTrash(detail.message.id)}>
                  ${trashIcon}
                </button>
              `}
            </div>
          </header>
          <div class="message-detail-content">
            ${this.detailHtmlView ? html`
              <iframe class="message-html-frame" src=${`/api/messages/${detail.message.id}/html`}
                title="Formatierte Ansicht der Nachricht" referrerpolicy="no-referrer"
                sandbox="allow-popups allow-popups-to-escape-sandbox"></iframe>
            ` : html`
              <div class="message-body">${this.renderBody(detail.body)}</div>
            `}
          </div>
        ` : html`
          <header class="message-detail-header">
            <button type="button" class="secondary-button detail-action icon-button"
              title="Zur Nachrichtenliste" aria-label="Zur Nachrichtenliste" @click=${this.closeDetail}>
              ${backIcon}
            </button>
            ${this.detailError ? html`<p role="alert">${this.detailError}</p>` : nothing}
            ${!this.detailError ? html`<p role="status">Nachricht wird geladen …</p>` : nothing}
          </header>
        `}
      </section>
    `;
  }

  private renderAttachments(detail: ArchiveMessageDetail) {
    const { message, attachments, attachmentsPending } = detail;
    if (attachmentsPending) {
      return html`
        <button type="button" class="secondary-button detail-action icon-button"
          title="Anhänge werden erfasst" aria-label="Anhänge aktualisieren"
          @click=${() => this.loadDetail(message.id)}>
          ${refreshIcon}
        </button>
      `;
    }
    if (attachments.length === 0) return nothing;

    return html`
      <mail-attachment-list .messageId=${message.id} .attachments=${attachments}
        .fileTypeIconsAvailable=${detail.fileTypeIconsAvailable}></mail-attachment-list>
    `;
  }

  private renderBody(body: string) {
    if (!body) {
      return "Für diese Nachricht ist kein lesbarer Text verfügbar.";
    }
    return splitMessageLinks(body).map(part => part.href
      ? html`<a href=${part.href} target=${part.href.startsWith("mailto:") ? nothing : "_blank"}
          rel="noopener noreferrer">${part.text}</a>`
      : part.text);
  }

  private async refreshFolders() {
    this.foldersRequest?.abort();
    const request = new AbortController();
    this.foldersRequest = request;
    try {
      const folders = await archiveApi.folders(request.signal);
      if (!request.signal.aborted) {
        this.folders = folders;
      }
    } catch {
      if (!request.signal.aborted) {
        this.showNotice("Die Ordner konnten nicht geladen werden.");
      }
    }
  }

  private async saveFolderOrder(event: CustomEvent<number[]>) {
    if (this.savingFolderOrder) return;

    this.savingFolderOrder = true;
    this.showNotice();
    try {
      await archiveApi.saveFolderOrder(event.detail);
    } catch (error) {
      this.showNotice(error instanceof Error ? error.message : "Die Reihenfolge konnte nicht gespeichert werden.");
    } finally {
      await this.refreshFolders();
      this.savingFolderOrder = false;
    }
  }

  private async loadMessages() {
    this.listRequest?.abort();
    const request = new AbortController();
    this.listRequest = request;
    this.error = "";
    try {
      const page = await archiveApi.messages(this.selection, this.pageSize, request.signal);
      if (!request.signal.aborted) {
        if (this.selection.offset > 0 && this.selection.offset >= page.total) {
          const offset = page.total === 0 ? 0 : Math.floor((page.total - 1) / page.pageSize) * page.pageSize;
          this.changeSelection({ ...this.selection, offset });
          return;
        }
        this.page = page;
      }
    } catch {
      if (!request.signal.aborted) {
        this.error = "Die Nachrichten konnten nicht geladen werden.";
      }
    } finally {
      if (this.listRequest === request) {
        this.listRequest = undefined;
      }
    }
  }

  private async loadDetail(id: number) {
    this.detailRequest?.abort();
    const request = new AbortController();
    this.detailRequest = request;
    this.detailError = "";
    try {
      const detail = await archiveApi.message(id, request.signal);
      if (!request.signal.aborted) {
        this.detail = detail;
        if (!detail.message.isRead) {
          void this.setRead([id], true);
        }
      }
    } catch {
      if (!request.signal.aborted) {
        this.detailError = "Die Nachricht konnte nicht geladen werden.";
      }
    }
  }

  private changeSelection(selection: ArchiveState, delayed = false) {
    window.clearTimeout(this.searchTimer);
    this.listRequest?.abort();
    this.closeDetail();
    this.closeCompose();
    this.page = undefined;
    this.error = "";
    this.selection = selection;
    const url = new URL(location.href);
    url.search = writeArchiveState(selection).toString();
    history.replaceState(null, "", url);
    if (delayed) {
      this.searchTimer = window.setTimeout(() => { void this.loadMessages(); }, SEARCH_DELAY_MS);
    } else {
      void this.loadMessages();
    }
  }

  private readonly restoreSelection = () => {
    this.changeSelection(readArchiveState(new URLSearchParams(location.search)));
  };

  private get selectedFolder() {
    const selection = this.selection.folder;
    return this.folders.find(folder => {
      if ("id" in selection) return folder.id === selection.id;
      if ("systemType" in selection) return folder.type === selection.systemType;
      return folder.name.toLowerCase() === selection.legacyName.toLowerCase();
    });
  }

  private selectFolder(event: CustomEvent<number>) {
    this.showFolders = false;
    this.managingFolders = false;
    this.managingRules = false;
    this.managingAccounts = false;
    this.changeSelection({ ...this.selection, folder: { id: event.detail }, offset: 0 });
  }

  private openFolderManager() {
    this.showFolders = false;
    this.managingRules = false;
    this.managingAccounts = false;
    this.showNotice();
    this.closeDetail();
    this.closeCompose();
    this.managingFolders = true;
    void this.refreshFolders();
  }

  private openRuleManager(sourceMessageId?: number) {
    this.showFolders = false;
    this.managingFolders = false;
    this.managingAccounts = false;
    this.showNotice();
    this.closeDetail();
    this.closeCompose();
    this.ruleSourceId = sourceMessageId;
    this.managingRules = true;
    void this.loadRules();
  }

  private openAccountManager() {
    this.showFolders = false;
    this.managingFolders = false;
    this.managingRules = false;
    this.showNotice();
    this.closeDetail();
    this.closeCompose();
    this.managingAccounts = true;
    void this.loadAccounts();
  }

  private async loadAccounts() {
    try {
      const accounts = await archiveApi.accounts();
      if (this.managingAccounts || this.managingRules) {
        this.accounts = accounts;
      }
    } catch {
      if (this.managingAccounts) {
        this.showNotice("Die Konten konnten nicht geladen werden.");
      }
    }
  }

  private accountsChanged() {
    void this.loadAccounts();
    void this.refreshFolders();
    void this.loadMessages();
  }

  private accountTested() {
    void this.loadAccounts();
  }

  private clearRuleSource() {
    this.ruleSourceId = undefined;
  }

  private rulesChanged() {
    void this.loadRules();
  }

  private ruleExecuted(event: CustomEvent<number>) {
    const count = event.detail;
    const result = count === 0 ? "Keine Mail geändert."
      : count === 1 ? "1 Mail geändert." : `${numberFormat.format(count)} Mails geändert.`;
    this.showNotice(`Regel ausgeführt. ${result}`);
    void this.refreshFolders();
    void this.loadMessages();
  }

  private async loadRules() {
    try {
      const [rules, accounts] = await Promise.all([archiveApi.rules(), archiveApi.accounts()]);
      if (this.managingRules) {
        this.rules = rules;
        this.accounts = accounts;
      }
    } catch {
      if (this.managingRules) {
        this.showNotice("Die Regeln konnten nicht geladen werden.");
      }
    }
  }

  private foldersChanged(event: CustomEvent<FolderChange>) {
    const { removedId, targetId } = event.detail;
    if (removedId !== undefined && this.selectedFolder?.id === removedId) {
      this.changeSelection({ ...this.selection, folder: targetId ? { id: targetId } : INBOX_SELECTION, offset: 0 });
    } else {
      void this.loadMessages();
    }
    void this.refreshFolders();
  }

  private selectSort(event: CustomEvent<SortColumn>) {
    this.changeSelection(changeSort(this.selection, event.detail));
  }

  private changeSearch(event: InputEvent) {
    const search = (event.currentTarget as HTMLInputElement).value;
    this.changeSelection({ ...this.selection, search, offset: 0 }, true);
  }

  private submitSearch(event: SubmitEvent) {
    event.preventDefault();
    window.clearTimeout(this.searchTimer);
    void this.loadMessages();
  }

  private changePage(offset: number) {
    this.changeSelection({ ...this.selection, offset: Math.max(0, this.selection.offset + offset) });
  }

  private openMessage(event: CustomEvent<number>) {
    this.activeId = event.detail;
    this.detail = undefined;
    this.detailHtmlView = true;
    void this.loadDetail(event.detail);
  }

  private closeDetail() {
    this.detailRequest?.abort();
    this.activeId = undefined;
    this.detail = undefined;
    this.detailError = "";
    this.detailHtmlView = true;
  }

  private async dropFolder(event: CustomEvent<{ ids: readonly number[]; folder: ArchiveFolder }>) {
    const { ids, folder } = event.detail;
    if (this.movingMessages || folder.id === this.selectedFolder?.id) return;

    this.movingMessages = true;
    const description = ids.length === 1 ? "Nachricht" : `${ids.length} Nachrichten`;
    const destination = folder.type === "trash" ? "in den Papierkorb" : `nach „${folder.name}“`;
    this.showNotice();
    try {
      await archiveApi.moveMessages(ids, folder.id);
      this.showNotice(`${description} ${destination} verschoben.`);
      await Promise.all([this.refreshFolders(), this.loadMessages()]);
    } catch {
      this.showNotice(ids.length === 1
        ? `Die Nachricht konnte nicht ${destination} verschoben werden.`
        : `Die Nachrichten konnten nicht ${destination} verschoben werden.`);
    } finally {
      this.movingMessages = false;
    }
  }

  private changeRead(event: CustomEvent<ReadChange>) {
    void this.setRead(event.detail.ids, event.detail.isRead);
  }

  private async setRead(ids: readonly number[], isRead: boolean) {
    try {
      if (ids.length === 1) {
        await archiveApi.setRead(ids[0], isRead);
      } else {
        await archiveApi.setMessagesRead(ids, isRead);
      }
      const updatedIds = new Set(ids);
      if (this.detail && updatedIds.has(this.detail.message.id)) {
        this.detail = { ...this.detail, message: { ...this.detail.message, isRead } };
      }
      if (this.page) {
        this.page = {
          ...this.page,
          messages: this.page.messages.map(message => updatedIds.has(message.id) ? { ...message, isRead } : message)
        };
      }
      if (this.listRequest && !this.listRequest.signal.aborted) {
        void this.loadMessages();
      }
      void this.refreshFolders();
    } catch {
      this.showNotice("Der Lesestatus konnte nicht gespeichert werden.");
    }
  }

  private onMoveMenuToggle(event: ToggleEvent) {
    if (event.newState === "closed") {
      this.moveMenuOpen = false;
      this.dismissMoveMenu?.();
      this.dismissMoveMenu = undefined;
      return;
    }

    this.moveMenuOpen = true;
    const trigger = this.querySelector<HTMLElement>(".move-menu-trigger");
    if (trigger) {
      this.dismissMoveMenu?.();
      this.dismissMoveMenu = dismissOnOutsideClick(this.moveMenu, trigger, () => this.closeMoveMenu());
      showContextMenu(this.moveMenu, trigger, new MouseEvent("click"), "end");
    }
  }

  private onMoveMenuKey(event: KeyboardEvent) {
    handleContextMenuKey(event, () => this.closeMoveMenu());
  }

  private closeMoveMenu() {
    this.dismissMoveMenu?.();
    this.dismissMoveMenu = undefined;
    this.moveMenu.hidePopover();
    this.moveMenuOpen = false;
    this.querySelector<HTMLElement>(".move-menu-trigger")?.focus({ preventScroll: true });
  }

  private moveFromMenu(folder: ArchiveFolder) {
    this.closeMoveMenu();
    if (this.activeId !== undefined) {
      void this.moveToFolder(this.activeId, folder);
    }
  }

  private async moveToFolder(id: number, folder: ArchiveFolder) {
    this.showNotice();
    try {
      await archiveApi.moveToFolder(id, folder.id);
      this.showNotice(`Nachricht nach „${folder.name}“ verschoben.`);
      await Promise.all([
        this.refreshFolders(),
        this.loadMessages(),
        this.activeId === id ? this.loadDetail(id) : undefined
      ]);
    } catch {
      this.showNotice(`Die Nachricht konnte nicht nach „${folder.name}“ verschoben werden.`);
    }
  }

  private async moveToTrash(id: number) {
    if (this.movingToTrash.has(id)) return;

    this.movingToTrash = new Set(this.movingToTrash).add(id);
    this.showNotice();
    try {
      await archiveApi.moveToTrash(id);
      if (this.activeId === id) {
        this.closeDetail();
      }
      this.showNotice("Nachricht in den Papierkorb verschoben.");
      await Promise.all([this.refreshFolders(), this.loadMessages()]);
    } catch {
      this.showNotice("Die Nachricht konnte nicht in den Papierkorb verschoben werden.");
    } finally {
      const pending = new Set(this.movingToTrash);
      pending.delete(id);
      this.movingToTrash = pending;
    }
  }
}
