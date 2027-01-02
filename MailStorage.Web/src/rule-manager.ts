import { LitElement, html, nothing, type PropertyValues } from "lit";
import { customElement, property, query, state } from "lit/decorators.js";
import { repeat } from "lit/directives/repeat.js";
import {
  archiveApi,
  type ArchiveAccount,
  type ArchiveFolder,
  type MailRule,
  type MessageRuleSource,
  type RuleCondition,
  type RuleField
} from "./archive-api";
import { handleContextMenuKey, showContextMenu } from "./context-menu";
import { errorMessage } from "./error-message";
import { sortByName } from "./name-order";
import {
  defaultOperator,
  describeCondition,
  draftToInput,
  emptyRuleDraft,
  MAX_RULE_CONDITION_LENGTH,
  MAX_RULE_CONDITIONS,
  newRuleCondition,
  RULE_FIELD_LABELS,
  RULE_OPERATOR_LABELS,
  RULE_OPERATORS,
  ruleToDraft,
  ruleToInput,
  sourceSuggestions,
  type RuleDraft
} from "./rule-form";

@customElement("mail-rule-manager")
export class RuleManager extends LitElement {
  @property({ attribute: false }) accessor rules: readonly MailRule[] = [];
  @property({ attribute: false }) accessor folders: readonly ArchiveFolder[] = [];
  @property({ attribute: false }) accessor accounts: readonly ArchiveAccount[] = [];
  @property({ attribute: false }) accessor sourceMessageId: number | undefined;
  @state() private accessor draft: RuleDraft = emptyRuleDraft();
  @state() private accessor source: MessageRuleSource | undefined;
  @state() private accessor sourceError = "";
  @state() private accessor saving = false;
  @state() private accessor error = "";
  @state() private accessor confirmingDelete: number | undefined;
  @state() private accessor selection: { id: number; trigger: HTMLButtonElement } | undefined;
  @query(".rule-menu") private accessor menu!: HTMLElement;
  @query("#rule-source-body") private accessor sourceBody!: HTMLTextAreaElement | null;
  private sourceRequest?: AbortController;

  protected override createRenderRoot() {
    return this;
  }

  protected override willUpdate(changed: PropertyValues<this>) {
    if (!changed.has("sourceMessageId")) return;

    this.sourceRequest?.abort();
    this.source = undefined;
    this.sourceError = "";
    if (this.sourceMessageId !== undefined) {
      void this.loadSource(this.sourceMessageId);
    }
  }

  protected override updated(changed: PropertyValues<this>) {
    if (changed.has("sourceMessageId") && this.sourceMessageId !== undefined) {
      this.querySelector<HTMLInputElement>("#rule-name")?.focus();
    }
  }

  override disconnectedCallback() {
    this.sourceRequest?.abort();
    super.disconnectedCallback();
  }

  protected override render() {
    const selected = this.rules.find((rule) => rule.id === this.selection?.id);

    return html`
      ${this.renderForm()} ${this.error ? html`<p class="rule-manager-error" role="alert">${this.error}</p>` : nothing}
      ${this.renderRules()}
      <div
        class="rule-menu"
        id="rule-menu"
        popover="auto"
        role="menu"
        aria-label=${selected ? `Aktionen für ${selected.name}` : "Regelaktionen"}
        @toggle=${this.onMenuToggle}
        @keydown=${this.onMenuKey}
      >
        ${selected ? this.renderMenuActions(selected) : nothing}
      </div>
    `;
  }

  private renderForm() {
    const draft = this.draft;
    const targetFolders = sortByName(this.folders);
    return html`
      <form class="rule-form" @submit=${this.save}>
        <div class="rule-form-grid">
          <label for="rule-name">
            Regelname
            <input
              id="rule-name"
              required
              maxlength="255"
              ?disabled=${this.saving}
              .value=${draft.name}
              @input=${this.changeName}
            />
          </label>
          <label for="rule-target-folder">
            Zielordner
            <select
              id="rule-target-folder"
              ?disabled=${this.saving}
              .value=${String(draft.targetFolderId ?? "")}
              @change=${this.changeTargetFolder}
            >
              <option value="">Keinen Zielordner</option>
              ${targetFolders.map((folder) => html`<option value=${folder.id}>${folder.name}</option>`)}
            </select>
          </label>
          <label for="rule-account">
            Konto
            <select
              id="rule-account"
              ?disabled=${this.saving}
              .value=${draft.accountId === null ? "" : String(draft.accountId)}
              @change=${this.changeAccount}
            >
              <option value="">Alle Konten</option>
              ${this.accounts.map((account) => html` <option value=${account.id}>${account.displayName}</option> `)}
            </select>
          </label>
        </div>
        <div class="rule-options">
          <label for="rule-enabled">
            <input
              id="rule-enabled"
              type="checkbox"
              .checked=${draft.isEnabled}
              ?disabled=${this.saving}
              @change=${this.changeEnabled}
            />
            Aktiv
          </label>
          <label for="rule-mark-as-read">
            <input
              id="rule-mark-as-read"
              type="checkbox"
              .checked=${draft.markAsRead}
              ?disabled=${this.saving}
              @change=${this.changeMarkAsRead}
            />
            Als gelesen markieren
          </label>
        </div>
        ${this.renderSource()}
        <div class="rule-conditions-editor">
          ${draft.conditions.map((condition, index) => this.renderCondition(condition, index))}
        </div>
        <div class="rule-form-actions">
          <button
            type="button"
            class="secondary-button"
            ?disabled=${this.saving || draft.conditions.length >= MAX_RULE_CONDITIONS}
            @click=${this.addCondition}
          >
            Bedingung hinzufügen
          </button>
          <button type="submit" class="secondary-button" ?disabled=${this.saving || draft.conditions.length === 0}>
            ${draft.id === undefined ? "Regel speichern" : "Regel aktualisieren"}
          </button>
          ${
            draft.id === undefined && this.sourceMessageId === undefined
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

  private renderSource() {
    if (this.sourceMessageId === undefined) return nothing;
    if (this.sourceError) return html`<p class="rule-manager-error" role="alert">${this.sourceError}</p>`;
    if (!this.source) return html`<p role="status">Mailvorschläge werden geladen …</p>`;

    const suggestions = sourceSuggestions(this.source);
    const hasBody = Boolean(this.source.body.trim());
    return html`
      <div class="rule-source">
        ${
          suggestions.length
            ? html`
                <label for="rule-source-value">
                  Aus der Mail übernehmen
                  <select id="rule-source-value" ?disabled=${this.saving} @change=${this.addSourceSuggestion}>
                    <option value="">Vorschlag wählen</option>
                    ${suggestions.map(
                      (condition, index) => html`
                        <option value=${index}>${RULE_FIELD_LABELS[condition.field]} · ${condition.value}</option>
                      `
                    )}
                  </select>
                </label>
              `
            : nothing
        }
        ${
          hasBody
            ? html`
                <details>
                  <summary>Text aus der Mail übernehmen</summary>
                  <label for="rule-source-body">
                    Mailtext
                    <textarea id="rule-source-body" .value=${this.source.body} rows="6" readonly></textarea>
                  </label>
                  <button
                    type="button"
                    class="secondary-button"
                    ?disabled=${this.saving}
                    @click=${this.addBodySelection}
                  >
                    Markierten Text übernehmen
                  </button>
                </details>
              `
            : nothing
        }
        ${suggestions.length || hasBody ? nothing : html`<p>Diese Mail enthält keine Vorschläge.</p>`}
      </div>
    `;
  }

  private async loadSource(id: number) {
    const request = new AbortController();
    this.sourceRequest = request;
    try {
      const source = await archiveApi.ruleSource(id, request.signal);
      if (!request.signal.aborted) this.source = source;
    } catch {
      if (!request.signal.aborted) this.sourceError = "Die Vorschläge aus der Mail konnten nicht geladen werden.";
    }
  }

  private addSourceSuggestion(event: Event) {
    const select = event.currentTarget as HTMLSelectElement;
    if (this.source && select.value !== "") {
      const condition = sourceSuggestions(this.source)[Number(select.value)];
      if (condition) this.addSuggestedCondition(condition);
    }
    select.value = "";
  }

  private addBodySelection() {
    const body = this.sourceBody;
    if (!body) return;

    const value = body.value.slice(body.selectionStart, body.selectionEnd).trim();
    if (!value || value.length > MAX_RULE_CONDITION_LENGTH) {
      this.error = `Markiere im Mailtext zwischen 1 und ${MAX_RULE_CONDITION_LENGTH} Zeichen.`;
      return;
    }

    this.addSuggestedCondition({ ...newRuleCondition("body"), value });
  }

  private addSuggestedCondition(condition: RuleCondition) {
    const current = this.draft.conditions;
    if (
      current.some(
        (item) =>
          item.field === condition.field && item.operator === condition.operator && item.value === condition.value
      )
    )
      return;

    const emptyIndex = current.findIndex((item) => !item.value.trim());
    if (emptyIndex < 0 && current.length >= MAX_RULE_CONDITIONS) {
      this.error = `Eine Regel kann bis zu ${MAX_RULE_CONDITIONS} Bedingungen enthalten.`;
      return;
    }

    const conditions =
      emptyIndex < 0
        ? [...current, condition]
        : current.map((item, index) => (index === emptyIndex ? condition : item));
    this.error = "";
    this.draft = { ...this.draft, conditions };
  }

  private renderCondition(condition: RuleDraft["conditions"][number], index: number) {
    const number = index + 1;
    return html`
      <div class="rule-condition-row">
        <label>
          <span class="sr-only">Feld für Bedingung ${number}</span>
          <select
            aria-label=${`Feld für Bedingung ${number}`}
            ?disabled=${this.saving}
            .value=${condition.field}
            @change=${(event: Event) => this.changeField(index, event)}
          >
            ${(Object.keys(RULE_FIELD_LABELS) as RuleField[]).map(
              (field) => html` <option value=${field}>${RULE_FIELD_LABELS[field]}</option> `
            )}
          </select>
        </label>
        <label>
          <span class="sr-only">Operator für Bedingung ${number}</span>
          <select
            aria-label=${`Operator für Bedingung ${number}`}
            ?disabled=${this.saving}
            .value=${condition.operator}
            @change=${(event: Event) => this.changeOperator(index, event)}
          >
            ${RULE_OPERATORS[condition.field].map(
              (operator) => html` <option value=${operator}>${RULE_OPERATOR_LABELS[operator]}</option> `
            )}
          </select>
        </label>
        ${
          condition.field === "body"
            ? html`
                <textarea
                  aria-label=${`Wert für Bedingung ${number}`}
                  required
                  maxlength=${MAX_RULE_CONDITION_LENGTH}
                  rows="2"
                  placeholder="Text in der Mail"
                  ?disabled=${this.saving}
                  .value=${condition.value}
                  @input=${(event: Event) => this.changeValue(index, event)}
                ></textarea>
              `
            : html`
                <input
                  aria-label=${`Wert für Bedingung ${number}`}
                  required
                  maxlength=${MAX_RULE_CONDITION_LENGTH}
                  placeholder=${condition.field === "subject" ? "Text im Betreff" : "name@example.com oder example.com"}
                  ?disabled=${this.saving}
                  .value=${condition.value}
                  @input=${(event: Event) => this.changeValue(index, event)}
                />
              `
        }
        ${
          this.draft.conditions.length > 1
            ? html`
                <button
                  type="button"
                  class="secondary-button delete-button"
                  ?disabled=${this.saving}
                  aria-label=${`Bedingung ${number} entfernen`}
                  @click=${() => this.removeCondition(index)}
                >
                  Entfernen
                </button>
              `
            : nothing
        }
      </div>
    `;
  }

  private renderRules() {
    if (this.rules.length === 0) {
      return html`<p class="managed-rule-empty">Noch keine Regeln angelegt.</p>`;
    }

    const sortedRules = sortByName(this.rules);
    return html`
      <div class="managed-rule-table-wrapper">
        <table class="managed-rule-table" aria-label="Regeln verwalten">
          <thead>
            <tr>
              <th scope="col" aria-sort="ascending">Name</th>
              <th scope="col">Status</th>
              <th scope="col">Bedingungen</th>
              <th scope="col">Zielordner</th>
              <th scope="col">Konto</th>
              <th scope="col">Als gelesen markieren</th>
              <th scope="col">Aktionen</th>
            </tr>
          </thead>
          <tbody>
            ${repeat(
              sortedRules,
              (rule) => rule.id,
              (rule, index) => this.renderRule(rule, index)
            )}
          </tbody>
        </table>
      </div>
    `;
  }

  private renderRule(rule: MailRule, index: number) {
    const account = this.accounts.find((candidate) => candidate.id === rule.accountId);
    return html`
      <tr
        class="managed-rule"
        ?data-striped=${index % 2 === 1}
        ?data-active=${this.selection?.id === rule.id || this.confirmingDelete === rule.id}
      >
        <th scope="row">${rule.name}</th>
        <td>${rule.isEnabled ? "Aktiv" : "Deaktiviert"}</td>
        <td>
          <ul class="rule-conditions" role="list">
            ${rule.conditions.map((condition) => html`<li>${describeCondition(condition)}</li>`)}
          </ul>
        </td>
        <td>${rule.targetFolderName ?? "–"}</td>
        <td>${account?.displayName ?? "Alle Konten"}</td>
        <td>${rule.markAsRead ? "Ja" : "Nein"}</td>
        <td class="managed-rule-actions">
          <button
            type="button"
            class="secondary-button rule-menu-trigger"
            popovertarget="rule-menu"
            aria-label=${`Aktionen für ${rule.name}`}
            aria-haspopup="menu"
            aria-controls="rule-menu"
            aria-expanded=${this.selection?.id === rule.id}
            ?disabled=${this.saving}
            @click=${(event: MouseEvent) => this.toggleMenu(event, rule.id)}
          >
            Aktionen
          </button>
        </td>
      </tr>
      ${
        this.confirmingDelete === rule.id
          ? html`
              <tr class="managed-rule-detail">
                <td colspan="7">
                  <div class="folder-removal rule-removal">
                    <span>Regel „${rule.name}“ löschen?</span>
                    <div class="rule-form-actions">
                      <button
                        type="button"
                        class="secondary-button delete-button"
                        ?disabled=${this.saving}
                        @click=${() => this.deleteRule(rule)}
                      >
                        Regel löschen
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

  private renderMenuActions(rule: MailRule) {
    return html`
      <button type="button" role="menuitem" tabindex="-1" @click=${() => this.toggleRule(rule)}>
        ${rule.isEnabled ? "Deaktivieren" : "Aktivieren"}
      </button>
      <button type="button" role="menuitem" tabindex="-1" @click=${() => this.executeRule(rule.id)}>Ausführen</button>
      <button type="button" role="menuitem" tabindex="-1" @click=${() => this.editRule(rule)}>Bearbeiten</button>
      <button
        type="button"
        role="menuitem"
        tabindex="-1"
        class="rule-menu-delete"
        @click=${() => this.confirmDelete(rule)}
      >
        Löschen
      </button>
    `;
  }

  private async toggleMenu(event: MouseEvent, id: number) {
    event.preventDefault();
    if (this.saving) return;

    if (this.selection?.id === id && this.menu.matches(":popover-open")) {
      this.closeMenu();
      return;
    }

    const trigger = event.currentTarget as HTMLButtonElement;
    const selection = { id, trigger };
    this.selection = selection;
    await this.updateComplete;
    if (this.selection === selection && trigger.isConnected) {
      showContextMenu(this.menu, trigger, event, "end");
    }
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

  private editRule(rule: MailRule) {
    this.closeMenu();
    this.clearSource();
    this.confirmingDelete = undefined;
    this.error = "";
    this.draft = ruleToDraft(rule);
    void this.updateComplete.then(() => this.querySelector<HTMLInputElement>("#rule-name")?.focus());
  }

  private resetDraft() {
    this.clearSource();
    this.error = "";
    this.draft = emptyRuleDraft();
  }

  private clearSource() {
    this.sourceRequest?.abort();
    if (this.sourceMessageId !== undefined) this.dispatchEvent(new CustomEvent("rule-source-clear"));
  }

  private changeName(event: Event) {
    this.draft = { ...this.draft, name: (event.currentTarget as HTMLInputElement).value };
  }

  private changeTargetFolder(event: Event) {
    const value = (event.currentTarget as HTMLSelectElement).value;
    this.draft = { ...this.draft, targetFolderId: value ? Number(value) : null };
  }

  private changeAccount(event: Event) {
    const value = (event.currentTarget as HTMLSelectElement).value;
    this.draft = { ...this.draft, accountId: value ? Number(value) : null };
  }

  private changeEnabled(event: Event) {
    this.draft = { ...this.draft, isEnabled: (event.currentTarget as HTMLInputElement).checked };
  }

  private changeMarkAsRead(event: Event) {
    this.draft = { ...this.draft, markAsRead: (event.currentTarget as HTMLInputElement).checked };
  }

  private addCondition() {
    this.draft = { ...this.draft, conditions: [...this.draft.conditions, newRuleCondition()] };
  }

  private removeCondition(index: number) {
    this.draft = {
      ...this.draft,
      conditions: this.draft.conditions.filter((_, candidate) => candidate !== index)
    };
  }

  private changeField(index: number, event: Event) {
    const field = (event.currentTarget as HTMLSelectElement).value as RuleField;
    this.changeCondition(index, (condition) => ({
      ...condition,
      field,
      operator: defaultOperator(field)
    }));
  }

  private changeOperator(index: number, event: Event) {
    const operator = (event.currentTarget as HTMLSelectElement).value as RuleDraft["conditions"][number]["operator"];
    this.changeCondition(index, (condition) => ({ ...condition, operator }));
  }

  private changeValue(index: number, event: Event) {
    const value = (event.currentTarget as HTMLInputElement | HTMLTextAreaElement).value;
    this.changeCondition(index, (condition) => ({ ...condition, value }));
  }

  private changeCondition(
    index: number,
    update: (condition: RuleDraft["conditions"][number]) => RuleDraft["conditions"][number]
  ) {
    this.draft = {
      ...this.draft,
      conditions: this.draft.conditions.map((condition, candidate) =>
        candidate === index ? update(condition) : condition
      )
    };
  }

  private async save(event: SubmitEvent) {
    event.preventDefault();
    const input = draftToInput(this.draft);
    if (!input) {
      this.error = "Wähle ein Zielordner oder „Als gelesen markieren“.";
      return;
    }

    await this.run(async () => {
      if (this.draft.id === undefined) {
        await archiveApi.createRule(input);
      } else {
        await archiveApi.updateRule(this.draft.id, input);
      }
      this.draft = emptyRuleDraft();
      this.clearSource();
      this.dispatchEvent(new CustomEvent("rules-change"));
    });
  }

  private toggleRule(rule: MailRule) {
    this.closeMenu();
    const input = { ...ruleToInput(rule), isEnabled: !rule.isEnabled };
    void this.run(async () => {
      await archiveApi.updateRule(rule.id, input);
      if (this.draft.id === rule.id) this.draft = { ...this.draft, isEnabled: input.isEnabled };
      this.dispatchEvent(new CustomEvent("rules-change"));
    });
  }

  private confirmDelete(rule: MailRule) {
    this.closeMenu();
    this.error = "";
    this.confirmingDelete = rule.id;
    void this.updateComplete.then(() =>
      this.querySelector<HTMLButtonElement>(".managed-rule-detail .delete-button")?.focus()
    );
  }

  private deleteRule(rule: MailRule) {
    void this.run(async () => {
      await archiveApi.deleteRule(rule.id);
      this.confirmingDelete = undefined;
      if (this.draft.id === rule.id) {
        this.draft = emptyRuleDraft();
      }
      this.dispatchEvent(new CustomEvent("rules-change"));
    });
  }

  private executeRule(id: number) {
    this.closeMenu();
    void this.run(async () => {
      const appliedCount = await archiveApi.executeRule(id);
      this.dispatchEvent(new CustomEvent<number>("rule-executed", { detail: appliedCount }));
    });
  }

  private async run(action: () => Promise<void>) {
    if (this.saving) return;
    this.saving = true;
    this.error = "";
    try {
      await action();
    } catch (error) {
      this.error = errorMessage(error, "Die Regel konnte nicht gespeichert werden.");
    } finally {
      this.saving = false;
    }
  }
}
