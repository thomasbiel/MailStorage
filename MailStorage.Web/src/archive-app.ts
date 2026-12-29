import { LitElement, html, nothing } from "lit";
import { customElement, state } from "lit/decorators.js";
import {
  archiveApi,
  type ArchiveAccount,
  type ArchiveFlag,
  type ArchiveMessageDetail,
  type ArchivePage,
  type ComposeDraft,
  type FlagRule
} from "./archive-api";
import {
  changeSort, INBOX_FLAG_NAME, MAX_SEARCH_LENGTH, readArchiveState, writeArchiveState, type ArchiveState, type SortColumn
} from "./archive-state";
import "./flag-list";
import "./flag-manager";
import "./rule-manager";
import "./attachment-list";
import type { FlagChange } from "./flag-manager";
import { formatMailSize } from "./mail-size";
import { splitMessageLinks } from "./message-links";
import { formatMailDate, type ComposeRequest, type ReadChange } from "./message-list";
import "./archive.css";

const SEARCH_DELAY_MS = 220;
const NOTICE_DURATION_MS = 5000;
const numberFormat = new Intl.NumberFormat("de-DE");

@customElement("mailstorage-app")
export class ArchiveApp extends LitElement {
  @state() private accessor selection = readArchiveState(new URLSearchParams(location.search));
  @state() private accessor flags: ArchiveFlag[] = [];
  @state() private accessor page: ArchivePage | undefined;
  @state() private accessor detail: ArchiveMessageDetail | undefined;
  @state() private accessor activeId: number | undefined;
  @state() private accessor error = "";
  @state() private accessor detailError = "";
  @state() private accessor notice = "";
  @state() private accessor showFlags = false;
  @state() private accessor movingToTrash = new Set<number>();
  @state() private accessor managingFlags = false;
  @state() private accessor managingRules = false;
  @state() private accessor rules: FlagRule[] = [];
  @state() private accessor accounts: ArchiveAccount[] = [];
  @state() private accessor savingFlagOrder = false;
  @state() private accessor composition: ComposeRequest | undefined;
  @state() private accessor draft: ComposeDraft | undefined;
  @state() private accessor composeError = "";
  @state() private accessor sending = false;
  private flagsRequest?: AbortController;
  private listRequest?: AbortController;
  private detailRequest?: AbortController;
  private composeRequest?: AbortController;
  private searchTimer?: number;
  private noticeTimer?: number;

  protected override createRenderRoot() {
    return this;
  }

  override connectedCallback() {
    super.connectedCallback();
    window.addEventListener("popstate", this.restoreSelection);
    void this.refreshFlags();
    void this.loadMessages();
  }

  override disconnectedCallback() {
    super.disconnectedCallback();
    window.removeEventListener("popstate", this.restoreSelection);
    window.clearTimeout(this.searchTimer);
    window.clearTimeout(this.noticeTimer);
    this.flagsRequest?.abort();
    this.listRequest?.abort();
    this.detailRequest?.abort();
    this.composeRequest?.abort();
  }

  protected override render() {
    return html`
      <header class="app-bar">
        <a class="brand" href="/" aria-label="MailStorage Startseite">
          <span class="brand-icon" aria-hidden="true"></span>MailStorage
        </a>
        <form class="search-form" role="search" @submit=${this.submitSearch}>
          <label class="sr-only" for="archive-search">Archiv durchsuchen</label>
          <span class="search-icon" aria-hidden="true"></span>
          <input id="archive-search" type="search" maxlength=${MAX_SEARCH_LENGTH}
            placeholder="Text in Mails suchen" .value=${this.selection.search} @input=${this.changeSearch}>
        </form>
      </header>
      <div class="workspace">
        <aside id="archive-flags" class="sidebar ${this.showFlags ? "sidebar-open" : ""}">
          <mail-flag-list .flags=${this.flags} .selected=${this.selection.flag}
            .trashSelected=${this.selection.trash} .managing=${this.managingFlags}
            .managingRules=${this.managingRules} .savingOrder=${this.savingFlagOrder}
            @flag-select=${this.selectFlag} @trash-select=${this.selectTrash}
            @flag-drop=${this.dropFlag} @trash-drop=${this.dropInTrash}
            @flag-manage=${this.openFlagManager} @rule-manage=${this.openRuleManager}
            @flag-order=${this.saveFlagOrder}>
          </mail-flag-list>
        </aside>
        <main class="content ${this.activeId === undefined && !this.managingFlags && !this.managingRules
          && !this.composition ? "list-content" : ""}"
          aria-label=${this.managingFlags ? "Flag-Verwaltung" : this.managingRules ? "Regel-Verwaltung" : "Nachrichten"}>
          <div class="list-toolbar">
            <button class="flags-toggle secondary-button" aria-controls="archive-flags"
              aria-expanded=${this.showFlags} @click=${() => { this.showFlags = !this.showFlags; }}>Flags</button>
          </div>
          ${this.managingFlags ? this.renderFlagManager()
            : this.managingRules ? this.renderRuleManager()
              : this.composition ? this.renderCompose()
                : this.activeId === undefined ? this.renderList() : this.renderDetail()}
        </main>
      </div>
      ${this.notice ? html`<p class="notice" role="status">${this.notice}</p>` : nothing}
    `;
  }

  private showNotice(message = "") {
    window.clearTimeout(this.noticeTimer);
    this.notice = message;
    this.noticeTimer = message && this.isConnected
      ? window.setTimeout(() => this.showNotice(), NOTICE_DURATION_MS)
      : undefined;
  }

  private renderFlagManager() {
    return html`
      <section class="detail-card">
        <mail-flag-manager .flags=${this.flags} @flags-change=${this.flagsChanged}></mail-flag-manager>
      </section>
    `;
  }

  private renderRuleManager() {
    return html`
      <section class="detail-card">
        <mail-rule-manager .rules=${this.rules} .flags=${this.flags} .accounts=${this.accounts}
          @rules-change=${this.rulesChanged} @rule-executed=${this.ruleExecuted}></mail-rule-manager>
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
      return html`<p class="empty-state">${this.selection.trash && !this.selection.search.trim()
        ? "Der Papierkorb ist leer."
        : "Keine passenden Nachrichten gefunden."}</p>`;
    }

    const page = this.page;
    const offset = this.selection.offset;
    return html`
      <section class="list-card" style=${`--mail-page-size: ${page.pageSize}`}>
        <mail-message-list .messages=${page.messages} .sort=${this.selection.sort}
          .direction=${this.selection.direction} .canDrag=${!this.selection.trash}
          @message-sort=${this.selectSort} @message-open=${this.openMessage}
          @message-read=${this.changeRead} @message-compose=${this.openCompose}>
        </mail-message-list>
        ${page.total > page.pageSize ? html`
          <div class="pagination" aria-label="Ergebnisseiten">
            <span>${numberFormat.format(offset + 1)}–${numberFormat.format(offset + page.messages.length)}
              von ${numberFormat.format(page.total)}</span>
            <div class="pagination-buttons">
              <button class="secondary-button" ?disabled=${offset === 0}
                @click=${() => this.changePage(-page.pageSize)}>Zurück</button>
              <button class="secondary-button" ?disabled=${offset + page.pageSize >= page.total}
                @click=${() => this.changePage(page.pageSize)}>Weiter</button>
            </div>
          </div>
        ` : nothing}
      </section>
    `;
  }

  private renderCompose() {
    const draft = this.draft;
    return html`
      <section class="detail-card">
        <button type="button" class="secondary-button detail-back" ?disabled=${this.sending}
          @click=${this.closeCompose}>← Zur Nachrichtenliste</button>
        <h2>${this.composition?.mode === "reply" ? "Antworten" : "Weiterleiten"}</h2>
        ${this.composeError ? html`<p role="alert">${this.composeError}</p>` : nothing}
        ${draft ? html`
          <form class="compose-form" @submit=${this.sendCompose}>
            <label for="compose-to">An</label>
            <input id="compose-to" name="to" .value=${draft.to} required ?disabled=${this.sending}>
            <label for="compose-subject">Betreff</label>
            <input id="compose-subject" name="subject" .value=${draft.subject} ?disabled=${this.sending}>
            <label for="compose-body">Nachricht</label>
            <textarea id="compose-body" name="body" rows="12" .value=${draft.body} ?disabled=${this.sending}></textarea>
            ${draft.attachments.length ? html`<p>Anhänge: ${draft.attachments.map(file => file.name).join(", ")}</p>` : nothing}
            ${!draft.canSend ? html`<p>Der Mailversand ist noch nicht eingerichtet.</p>` : nothing}
            <div class="detail-actions">
              <button type="submit" class="secondary-button" ?disabled=${this.sending || !draft.canSend}>Senden</button>
            </div>
          </form>
        ` : !this.composeError ? html`<p role="status">Entwurf wird vorbereitet …</p>` : nothing}
      </section>
    `;
  }

  private async openCompose(event: CustomEvent<ComposeRequest>) {
    this.closeCompose();
    this.showNotice();
    const composition = event.detail;
    this.composition = composition;
    const request = new AbortController();
    this.composeRequest = request;
    try {
      const draft = await archiveApi.composeDraft(composition.id, composition.mode, request.signal);
      if (request.signal.aborted) return;

      this.draft = draft;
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
  }

  private async sendCompose(event: SubmitEvent) {
    event.preventDefault();
    const composition = this.composition;
    if (!composition || this.sending || !this.draft?.canSend) return;

    const fields = new FormData(event.currentTarget as HTMLFormElement);
    this.sending = true;
    this.composeError = "";
    try {
      await archiveApi.sendMessage(composition.id, composition.mode, {
        to: String(fields.get("to") ?? ""),
        subject: String(fields.get("subject") ?? ""),
        body: String(fields.get("body") ?? "")
      });
      if (this.composition === composition) this.closeCompose();
      this.showNotice("Mail gesendet.");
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
    return html`
      <section class="detail-card">
        <button class="secondary-button detail-back" @click=${this.closeDetail}>← Zur Nachrichtenliste</button>
        ${this.detailError ? html`<p role="alert">${this.detailError}</p>` : nothing}
        ${!detail && !this.detailError ? html`<p role="status">Nachricht wird geladen …</p>` : nothing}
        ${detail ? html`
          <h2>${detail.message.subject || "(Ohne Betreff)"}</h2>
          <dl class="message-meta">
            <dt>Absender</dt><dd>${detail.message.sender || "–"}</dd>
            <dt>Empfänger</dt><dd>${detail.recipients || "–"}</dd>
            <dt>Eingangsdatum</dt><dd>${formatMailDate(detail.message.receivedAt)}</dd>
            <dt>Größe</dt><dd title=${size == null ? nothing : `${size} B`}>${formatMailSize(size)}</dd>
            <dt>Flags</dt><dd>${detail.flags.join(", ") || "–"}</dd>
          </dl>
          <div class="detail-actions">
            <a class="secondary-button" href=${`/api/messages/${detail.message.id}/eml`}>Original als .eml laden</a>
            ${detail.isTrashed ? nothing : html`
              <label>
                <span class="sr-only">Flag hinzufügen</span>
                <select aria-label="Flag hinzufügen" @change=${this.assignFromSelect}>
                  <option value="">Flag hinzufügen</option>
                  ${this.flags.filter(flag => !flag.isTrash).map(flag => html`
                    <option value=${flag.name} ?disabled=${detail.flags.includes(flag.name)}>${flag.name}</option>
                  `)}
                </select>
              </label>
              <button class="secondary-button delete-button" title="In den Papierkorb verschieben"
                ?disabled=${this.movingToTrash.has(detail.message.id)}
                @click=${() => this.moveToTrash(detail.message.id)}>Löschen</button>
            `}
          </div>
          ${this.renderAttachments(detail)}
          <div class="message-body">${this.renderBody(detail.body)}</div>
        ` : nothing}
      </section>
    `;
  }

  private renderAttachments(detail: ArchiveMessageDetail) {
    const { message, attachments, attachmentsPending } = detail;
    if (attachmentsPending) {
      return html`
        <p class="attachment-status">
          <span role="status">Anhänge werden erfasst.</span>
          <button type="button" class="secondary-button" @click=${() => this.loadDetail(message.id)}>
            Aktualisieren
          </button>
        </p>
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

  private async refreshFlags() {
    this.flagsRequest?.abort();
    const request = new AbortController();
    this.flagsRequest = request;
    try {
      const flags = await archiveApi.flags(request.signal);
      if (!request.signal.aborted) {
        this.flags = flags;
      }
    } catch {
      if (!request.signal.aborted) {
        this.showNotice("Die Flags konnten nicht geladen werden.");
      }
    }
  }

  private async saveFlagOrder(event: CustomEvent<number[]>) {
    if (this.savingFlagOrder) return;

    this.savingFlagOrder = true;
    this.showNotice();
    try {
      await archiveApi.saveFlagOrder(event.detail);
    } catch (error) {
      this.showNotice(error instanceof Error ? error.message : "Die Reihenfolge konnte nicht gespeichert werden.");
    } finally {
      await this.refreshFlags();
      this.savingFlagOrder = false;
    }
  }

  private async loadMessages() {
    this.listRequest?.abort();
    const request = new AbortController();
    this.listRequest = request;
    this.error = "";
    try {
      const page = await archiveApi.messages(this.selection, request.signal);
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
          void this.setRead(id, true);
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

  private selectFlag(event: CustomEvent<string>) {
    this.showFlags = false;
    this.managingFlags = false;
    this.managingRules = false;
    this.changeSelection({ ...this.selection, flag: event.detail, trash: false, offset: 0 });
  }

  private selectTrash() {
    this.showFlags = false;
    this.managingFlags = false;
    this.managingRules = false;
    this.changeSelection({ ...this.selection, flag: "", trash: true, offset: 0 });
  }

  private openFlagManager() {
    this.showFlags = false;
    this.managingRules = false;
    this.showNotice();
    this.closeDetail();
    this.closeCompose();
    this.managingFlags = true;
  }

  private openRuleManager() {
    this.showFlags = false;
    this.managingFlags = false;
    this.showNotice();
    this.closeDetail();
    this.closeCompose();
    this.managingRules = true;
    void this.loadRules();
  }

  private rulesChanged() {
    void this.loadRules();
  }

  private ruleExecuted(event: CustomEvent<number>) {
    const count = event.detail;
    const result = count === 0 ? "Keine Mail geändert."
      : count === 1 ? "1 Mail geändert." : `${numberFormat.format(count)} Mails geändert.`;
    this.showNotice(`Regel ausgeführt. ${result}`);
    void this.refreshFlags();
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

  private flagsChanged(event: CustomEvent<FlagChange>) {
    const { previous, name, trash = false } = event.detail;
    if (previous && this.selection.flag === previous) {
      this.changeSelection({ ...this.selection, flag: trash ? "" : name ?? INBOX_FLAG_NAME, trash, offset: 0 });
    } else {
      void this.loadMessages();
    }
    void this.refreshFlags();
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
    void this.loadDetail(event.detail);
  }

  private closeDetail() {
    this.detailRequest?.abort();
    this.activeId = undefined;
    this.detail = undefined;
    this.detailError = "";
  }

  private dropFlag(event: CustomEvent<{ id: number; flag: string }>) {
    void this.assignFlag(event.detail.id, event.detail.flag);
  }

  private dropInTrash(event: CustomEvent<number>) {
    void this.moveToTrash(event.detail);
  }

  private changeRead(event: CustomEvent<ReadChange>) {
    void this.setRead(event.detail.id, event.detail.isRead);
  }

  private async setRead(id: number, isRead: boolean) {
    try {
      await archiveApi.setRead(id, isRead);
      if (this.detail?.message.id === id) {
        this.detail = { ...this.detail, message: { ...this.detail.message, isRead } };
      }
      if (this.page) {
        this.page = {
          ...this.page,
          messages: this.page.messages.map(message => message.id === id ? { ...message, isRead } : message)
        };
      }
      if (this.listRequest && !this.listRequest.signal.aborted) {
        void this.loadMessages();
      }
      void this.refreshFlags();
    } catch {
      this.showNotice("Der Lesestatus konnte nicht gespeichert werden.");
    }
  }

  private assignFromSelect(event: Event) {
    const select = event.currentTarget as HTMLSelectElement;
    if (this.activeId !== undefined && select.value) {
      void this.assignFlag(this.activeId, select.value);
    }
    select.value = "";
  }

  private async assignFlag(id: number, flag: string) {
    this.showNotice();
    try {
      await archiveApi.assignFlag(id, flag);
      this.showNotice(`Flag „${flag}“ gesetzt.`);
      await Promise.all([
        this.refreshFlags(),
        this.loadMessages(),
        this.activeId === id ? this.loadDetail(id) : undefined
      ]);
    } catch {
      this.showNotice(`Das Flag „${flag}“ konnte nicht gesetzt werden.`);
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
      await Promise.all([this.refreshFlags(), this.loadMessages()]);
    } catch {
      this.showNotice("Die Nachricht konnte nicht in den Papierkorb verschoben werden.");
    } finally {
      const pending = new Set(this.movingToTrash);
      pending.delete(id);
      this.movingToTrash = pending;
    }
  }
}
