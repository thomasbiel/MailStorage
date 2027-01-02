import { LitElement, html, nothing } from "lit";
import { customElement, property, state } from "lit/decorators.js";
import { archiveApi, type ArchiveAccount, type ArchiveAccountInput, type AccountTestResult } from "./archive-api";
import { errorMessage } from "./error-message";

const DEFAULT_POP3_RETENTION_MONTHS = 3;
const MAX_POP3_RETENTION_MONTHS = 1200;
const DEFAULT_POP3_POLL_INTERVAL_MINUTES = 15;
const MAX_POP3_POLL_INTERVAL_MINUTES = 2147483647;
const DEFAULT_POP3_PORT = 995;
const DEFAULT_SMTP_PORT = 587;
const DEFAULT_POP3_SOCKET_OPTIONS = "SslOnConnect";
const DEFAULT_SMTP_SOCKET_OPTIONS = "StartTls";
const MIN_PORT = 1;
const MAX_PORT = 65535;
const MAX_FIELD_LENGTH = 255;

interface AccountDraft {
  id?: number;
  displayName: string;
  accountType: "pop3" | "archive";
  pop3Host: string;
  pop3Port: string;
  pop3SocketOptions: string;
  pop3UserName: string;
  pop3PollIntervalMinutes: string;
  pop3RetentionMonths: string;
  smtpHost: string;
  smtpPort: string;
  smtpSocketOptions: string;
}

function emptyAccountDraft(): AccountDraft {
  return {
    displayName: "",
    accountType: "pop3",
    pop3Host: "",
    pop3Port: String(DEFAULT_POP3_PORT),
    pop3SocketOptions: DEFAULT_POP3_SOCKET_OPTIONS,
    pop3UserName: "",
    pop3PollIntervalMinutes: String(DEFAULT_POP3_POLL_INTERVAL_MINUTES),
    pop3RetentionMonths: String(DEFAULT_POP3_RETENTION_MONTHS),
    smtpHost: "",
    smtpPort: String(DEFAULT_SMTP_PORT),
    smtpSocketOptions: DEFAULT_SMTP_SOCKET_OPTIONS
  };
}

function accountToDraft(account: ArchiveAccount): AccountDraft {
  return {
    id: account.id,
    displayName: account.displayName,
    accountType: account.accountType === "archive" ? "archive" : "pop3",
    pop3Host: account.pop3Host ?? "",
    pop3Port: String(account.pop3Port ?? DEFAULT_POP3_PORT),
    pop3SocketOptions: account.pop3SocketOptions ?? DEFAULT_POP3_SOCKET_OPTIONS,
    pop3UserName: account.pop3UserName ?? "",
    pop3PollIntervalMinutes: String(account.pop3PollIntervalMinutes ?? DEFAULT_POP3_POLL_INTERVAL_MINUTES),
    pop3RetentionMonths: account.pop3RetentionMonths == null ? "" : String(account.pop3RetentionMonths),
    smtpHost: account.smtpHost ?? "",
    smtpPort: String(account.smtpPort ?? DEFAULT_SMTP_PORT),
    smtpSocketOptions: account.smtpSocketOptions ?? DEFAULT_SMTP_SOCKET_OPTIONS
  };
}

function parsePort(value: string): number | null {
  const trimmed = value.trim();
  if (!trimmed) return null;
  const port = Number(trimmed);
  if (!Number.isInteger(port) || port < MIN_PORT || port > MAX_PORT) {
    throw new Error(`Bitte gültige Ports zwischen ${MIN_PORT} und ${MAX_PORT} angeben.`);
  }
  return port;
}

function formatLastFetch(lastFetchAt: string | null, lastFetchStatus: string | null): string {
  const status = lastFetchStatus ? ` – ${lastFetchStatus}` : "";
  if (!lastFetchAt) return lastFetchStatus ?? "";
  const parsed = new Date(lastFetchAt);
  if (Number.isNaN(parsed.getTime())) return `${lastFetchAt}${status}`;
  const timestamp = parsed.toLocaleString("de-DE", { dateStyle: "short", timeStyle: "short" });
  return `${timestamp} Uhr${status}`;
}

@customElement("mail-account-manager")
export class AccountManager extends LitElement {
  @property({ attribute: false }) accessor accounts: readonly ArchiveAccount[] = [];
  @state() private accessor draft: AccountDraft = emptyAccountDraft();
  @state() private accessor saving = false;
  @state() private accessor error = "";
  @state() private accessor confirmingDelete: number | undefined;
  @state() private accessor testing: ReadonlySet<number> = new Set<number>();
  @state() private accessor testResults: ReadonlyMap<number, AccountTestResult> = new Map();

  protected override createRenderRoot() {
    return this;
  }

  protected override render() {
    return html`
      ${this.renderForm()} ${this.error ? html`<p class="rule-manager-error" role="alert">${this.error}</p>` : nothing}
      ${
        this.accounts.length === 0
          ? html`<p class="managed-rule-empty">Noch keine Konten angelegt.</p>`
          : html`
              <div class="managed-account-table-wrapper">
                <table class="managed-account-table" aria-label="Konten verwalten">
                  <thead>
                    <tr>
                      <th scope="col">Name</th>
                      <th scope="col">Typ</th>
                      <th scope="col">Posteingang</th>
                      <th scope="col">Postausgang</th>
                      <th scope="col">Letzter Abruf</th>
                      <th scope="col">Aktionen</th>
                    </tr>
                  </thead>
                  <tbody>
                    ${this.accounts.map((account, index) => this.renderAccount(account, index))}
                  </tbody>
                </table>
              </div>
            `
      }
    `;
  }

  private renderForm() {
    const draft = this.draft;
    return html`
      <form class="rule-form account-form" @submit=${this.save}>
        <div class="rule-form-grid">
          <label for="account-name">
            Anzeigename
            <input
              id="account-name"
              required
              maxlength=${MAX_FIELD_LENGTH}
              ?disabled=${this.saving}
              .value=${draft.displayName}
              @input=${(event: Event) => this.updateField("displayName", event)}
            />
          </label>
        </div>
        ${
          draft.accountType === "pop3"
            ? html`
                <fieldset class="account-section">
                  <legend>Posteingang (POP3)</legend>
                  <div class="rule-form-grid">
                    <label for="account-pop3-host">
                      POP3-Server
                      <input
                        id="account-pop3-host"
                        required
                        maxlength=${MAX_FIELD_LENGTH}
                        ?disabled=${this.saving}
                        .value=${draft.pop3Host}
                        @input=${(event: Event) => this.updateField("pop3Host", event)}
                      />
                    </label>
                    <label for="account-pop3-port">
                      POP3-Port
                      <input
                        id="account-pop3-port"
                        type="number"
                        min=${MIN_PORT}
                        max=${MAX_PORT}
                        ?disabled=${this.saving}
                        .value=${draft.pop3Port}
                        @input=${(event: Event) => this.updateField("pop3Port", event)}
                      />
                    </label>
                    <label for="account-pop3-socket">
                      POP3-Verschlüsselung
                      <select
                        id="account-pop3-socket"
                        ?disabled=${this.saving}
                        .value=${draft.pop3SocketOptions}
                        @change=${(event: Event) => this.updateField("pop3SocketOptions", event)}
                      >
                        <option value="SslOnConnect">SSL/TLS</option>
                        <option value="StartTls">STARTTLS</option>
                        <option value="None">Keine</option>
                      </select>
                    </label>
                    <label for="account-pop3-user">
                      POP3-Benutzername
                      <input
                        id="account-pop3-user"
                        required
                        maxlength=${MAX_FIELD_LENGTH}
                        ?disabled=${this.saving}
                        .value=${draft.pop3UserName}
                        @input=${(event: Event) => this.updateField("pop3UserName", event)}
                      />
                    </label>
                    <label for="account-pop3-poll-interval">
                      Abrufintervall (Minuten)
                      <input
                        id="account-pop3-poll-interval"
                        type="number"
                        min="1"
                        max=${MAX_POP3_POLL_INTERVAL_MINUTES}
                        required
                        ?disabled=${this.saving}
                        .value=${draft.pop3PollIntervalMinutes}
                        @input=${(event: Event) => this.updateField("pop3PollIntervalMinutes", event)}
                      />
                    </label>
                    <label for="account-pop3-retention">
                      Aufbewahrung auf dem Server (Monate)
                      <input
                        id="account-pop3-retention"
                        type="number"
                        min="1"
                        max=${MAX_POP3_RETENTION_MONTHS}
                        placeholder="Unbegrenzt"
                        ?disabled=${this.saving}
                        .value=${draft.pop3RetentionMonths}
                        aria-describedby="account-pop3-retention-hint"
                        @input=${(event: Event) => this.updateField("pop3RetentionMonths", event)}
                      />
                    </label>
                  </div>
                  <p id="account-pop3-retention-hint" class="account-hint">
                    Ältere Mails werden lokal archiviert und vom Server gelöscht. Leer lassen für unbegrenzte
                    Aufbewahrung.
                  </p>
                </fieldset>
                <fieldset class="account-section">
                  <legend>Postausgang (SMTP, optional)</legend>
                  <div class="rule-form-grid">
                    <label for="account-smtp-host">
                      SMTP-Server
                      <input
                        id="account-smtp-host"
                        maxlength=${MAX_FIELD_LENGTH}
                        placeholder="optional"
                        ?disabled=${this.saving}
                        .value=${draft.smtpHost}
                        @input=${(event: Event) => this.updateField("smtpHost", event)}
                      />
                    </label>
                    <label for="account-smtp-port">
                      SMTP-Port
                      <input
                        id="account-smtp-port"
                        type="number"
                        min=${MIN_PORT}
                        max=${MAX_PORT}
                        ?disabled=${this.saving}
                        .value=${draft.smtpPort}
                        @input=${(event: Event) => this.updateField("smtpPort", event)}
                      />
                    </label>
                    <label for="account-smtp-socket">
                      SMTP-Verschlüsselung
                      <select
                        id="account-smtp-socket"
                        ?disabled=${this.saving}
                        .value=${draft.smtpSocketOptions}
                        @change=${(event: Event) => this.updateField("smtpSocketOptions", event)}
                      >
                        <option value="StartTls">STARTTLS</option>
                        <option value="SslOnConnect">SSL/TLS</option>
                        <option value="None">Keine</option>
                      </select>
                    </label>
                  </div>
                </fieldset>
                <p class="account-hint">
                  Passwörter bleiben im Betriebssystem-Tresor und werden nicht in der Datenbank gespeichert.
                </p>
              `
            : nothing
        }
        <div class="rule-form-actions">
          <button type="submit" class="secondary-button" ?disabled=${this.saving}>
            ${draft.id === undefined ? "Konto speichern" : "Konto aktualisieren"}
          </button>
          ${
            draft.id === undefined
              ? nothing
              : html`
                  <button type="button" class="secondary-button" ?disabled=${this.saving} @click=${this.resetDraft}>
                    Abbrechen
                  </button>
                `
          }
        </div>
      </form>
    `;
  }

  private renderAccount(account: ArchiveAccount, index: number) {
    const fetchStatus =
      account.lastFetchAt || account.lastFetchStatus
        ? formatLastFetch(account.lastFetchAt, account.lastFetchStatus)
        : "-";
    return html`
      <tr class="managed-account" ?data-striped=${index % 2 === 1} ?data-active=${this.confirmingDelete === account.id}>
        <th scope="row"><span class="managed-account-name">${account.displayName}</span></th>
        <td>${account.accountType === "pop3" ? "POP3" : "Archiv"}</td>
        <td>
          ${
            account.accountType === "pop3"
              ? html`${account.pop3Host ? `${account.pop3Host}:${account.pop3Port}` : "nicht konfiguriert"}
                ${this.renderTestIcon(account.id, "pop3")}`
              : "-"
          }
        </td>
        <td>
          ${
            account.accountType === "pop3"
              ? html`${account.smtpHost ? `${account.smtpHost}:${account.smtpPort}` : "nicht konfiguriert"}
                ${this.renderTestIcon(account.id, "smtp")}`
              : "-"
          }
        </td>
        <td class="managed-account-fetch">${fetchStatus}</td>
        <td class="managed-account-actions">
          <div class="rule-form-actions">
            ${
              account.accountType === "pop3"
                ? html`
                    <button
                      type="button"
                      class="secondary-button"
                      ?disabled=${this.saving || this.testing.has(account.id)}
                      aria-label=${`Konto "${account.displayName}" testen`}
                      @click=${() => this.testAccount(account.id)}
                    >
                      ${this.testing.has(account.id) ? "Test läuft…" : "Testen"}
                    </button>
                  `
                : nothing
            }
            <button
              type="button"
              class="secondary-button"
              ?disabled=${this.saving}
              aria-label=${`Konto "${account.displayName}" bearbeiten`}
              @click=${() => this.editAccount(account)}
            >
              Bearbeiten
            </button>
            <button
              type="button"
              class="secondary-button delete-button"
              ?disabled=${this.saving}
              aria-label=${`Konto "${account.displayName}" löschen`}
              @click=${() => {
                this.confirmingDelete = account.id;
              }}
            >
              Löschen
            </button>
          </div>
        </td>
      </tr>
      ${
        this.confirmingDelete === account.id
          ? html`
              <tr class="managed-account-detail">
                <td colspan="6">
                  <div class="folder-removal">
                    <span>Konto „${account.displayName}“ und alle archivierten Mails dieses Kontos löschen?</span>
                    <div class="rule-form-actions">
                      <button
                        type="button"
                        class="secondary-button delete-button"
                        ?disabled=${this.saving}
                        @click=${() => this.deleteAccount(account.id)}
                      >
                        Endgültig löschen
                      </button>
                      <button
                        type="button"
                        class="secondary-button"
                        ?disabled=${this.saving}
                        @click=${() => {
                          this.confirmingDelete = undefined;
                        }}
                      >
                        Abbrechen
                      </button>
                    </div>
                  </div>
                </td>
              </tr>
            `
          : nothing
      }
    `;
  }

  private renderTestIcon(accountId: number, service: "pop3" | "smtp") {
    if (this.testing.has(accountId)) {
      return html`
        <span
          class="account-test-icon testing"
          data-status="testing"
          role="status"
          title=${`${service.toUpperCase()}: Test läuft…`}
          aria-label=${`${service.toUpperCase()}: Test läuft`}
          >…</span
        >
      `;
    }

    const result = this.testResults.get(accountId);
    if (!result) return nothing;
    const check = service === "pop3" ? result.pop3 : result.smtp;
    const status =
      check.status === "ok"
        ? "erfolgreich"
        : check.status === "failed"
          ? (check.message ?? "fehlgeschlagen")
          : "nicht konfiguriert";
    const label = `${service.toUpperCase()}: ${status}`;
    const symbol = check.status === "ok" ? "✓" : check.status === "failed" ? "✕" : "–";
    return html`
      <span
        class="account-test-icon ${check.status}"
        data-status=${check.status}
        role="img"
        title=${label}
        aria-label=${label}
        >${symbol}</span
      >
    `;
  }

  private async testAccount(id: number) {
    if (this.testing.has(id)) return;
    this.testing = new Set(this.testing).add(id);
    const cleared = new Map(this.testResults);
    cleared.delete(id);
    this.testResults = cleared;
    this.error = "";
    try {
      const result = await archiveApi.testAccount(id);
      const next = new Map(this.testResults);
      next.set(id, result);
      this.testResults = next;
      if (result.pop3.status === "ok") this.dispatchEvent(new CustomEvent("account-tested"));
    } catch (error) {
      this.error = errorMessage(error, "Das Konto konnte nicht getestet werden.");
    } finally {
      const next = new Set(this.testing);
      next.delete(id);
      this.testing = next;
    }
  }

  private updateField(field: keyof Omit<AccountDraft, "id" | "accountType">, event: Event) {
    const value = (event.currentTarget as HTMLInputElement | HTMLSelectElement).value;
    this.draft = { ...this.draft, [field]: value };
  }

  private editAccount(account: ArchiveAccount) {
    this.error = "";
    this.confirmingDelete = undefined;
    this.draft = accountToDraft(account);
    void this.updateComplete.then(() => this.querySelector<HTMLInputElement>("#account-name")?.focus());
  }

  private resetDraft() {
    this.error = "";
    this.draft = emptyAccountDraft();
  }

  private buildInput(): ArchiveAccountInput {
    const draft = this.draft;
    const pop3 = draft.accountType === "pop3";
    const smtp = pop3 && Boolean(draft.smtpHost.trim());
    return {
      displayName: draft.displayName.trim(),
      accountType: draft.accountType,
      pop3Host: pop3 ? draft.pop3Host.trim() : null,
      pop3Port: pop3 ? parsePort(draft.pop3Port) : null,
      pop3SocketOptions: pop3 ? draft.pop3SocketOptions : null,
      pop3UserName: pop3 ? draft.pop3UserName.trim() : null,
      pop3PollIntervalMinutes: pop3 ? Number(draft.pop3PollIntervalMinutes) : null,
      pop3RetentionMonths: pop3 ? Number(draft.pop3RetentionMonths) : null,
      smtpHost: smtp ? draft.smtpHost.trim() : null,
      smtpPort: smtp ? parsePort(draft.smtpPort) : null,
      smtpSocketOptions: smtp ? draft.smtpSocketOptions : null
    };
  }

  private async save(event: SubmitEvent) {
    event.preventDefault();
    if (this.saving) return;
    this.saving = true;
    this.error = "";
    try {
      const input = this.buildInput();
      if (this.draft.id === undefined) {
        await archiveApi.createAccount(input);
      } else {
        await archiveApi.updateAccount(this.draft.id, input);
      }
      this.draft = emptyAccountDraft();
      this.dispatchEvent(new CustomEvent("accounts-change"));
    } catch (error) {
      this.error = errorMessage(error, "Das Konto konnte nicht gespeichert werden.");
    } finally {
      this.saving = false;
    }
  }

  private async deleteAccount(id: number) {
    if (this.saving) return;
    this.saving = true;
    this.error = "";
    try {
      await archiveApi.deleteAccount(id);
      if (this.draft.id === id) this.draft = emptyAccountDraft();
      const results = new Map(this.testResults);
      results.delete(id);
      this.testResults = results;
      this.confirmingDelete = undefined;
      this.dispatchEvent(new CustomEvent("accounts-change"));
    } catch (error) {
      this.error = errorMessage(error, "Das Konto konnte nicht gelöscht werden.");
    } finally {
      this.saving = false;
    }
  }
}
