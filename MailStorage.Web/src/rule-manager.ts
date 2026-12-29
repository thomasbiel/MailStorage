import { LitElement, html, nothing } from "lit";
import { customElement, property, query, state } from "lit/decorators.js";
import { repeat } from "lit/directives/repeat.js";
import { archiveApi, type ArchiveAccount, type ArchiveFlag, type FlagRule, type RuleField } from "./archive-api";
import { INBOX_FLAG_NAME } from "./archive-state";
import { handleContextMenuKey, isContextMenuShortcut, showContextMenu } from "./context-menu";
import {
  defaultOperator,
  describeCondition,
  draftToInput,
  emptyRuleDraft,
  newRuleCondition,
  RULE_FIELD_LABELS,
  RULE_OPERATOR_LABELS,
  RULE_OPERATORS,
  ruleToDraft,
  ruleToInput,
  type RuleDraft
} from "./rule-form";

const TRASH_TARGET = "trash";
const TRASH_NAME = "Papierkorb";

@customElement("mail-rule-manager")
export class RuleManager extends LitElement {
  @property({ attribute: false }) accessor rules: readonly FlagRule[] = [];
  @property({ attribute: false }) accessor flags: readonly ArchiveFlag[] = [];
  @property({ attribute: false }) accessor accounts: readonly ArchiveAccount[] = [];
  @state() private accessor draft: RuleDraft = emptyRuleDraft();
  @state() private accessor saving = false;
  @state() private accessor error = "";
  @state() private accessor selection: { id: number; trigger: HTMLElement } | undefined;
  @query(".rule-menu") private accessor menu!: HTMLElement;

  protected override createRenderRoot() {
    return this;
  }

  protected override render() {
    const targetFlags = this.flags.filter(flag =>
      flag.id !== null && !flag.isTrash && flag.name !== INBOX_FLAG_NAME);
    const selected = this.rules.find(rule => rule.id === this.selection?.id);

    return html`
      ${this.renderForm(targetFlags)}
      ${this.error ? html`<p class="rule-manager-error" role="alert">${this.error}</p>` : nothing}
      <ul class="managed-rules">
        ${this.rules.length === 0
          ? html`<li class="managed-rule-empty">Noch keine Regeln angelegt.</li>`
          : repeat(this.rules, rule => rule.id, rule => this.renderRule(rule))}
      </ul>
      <div class="rule-menu" id="rule-menu" popover="auto" role="menu"
        aria-label=${selected ? `Aktionen für ${selected.name}` : "Regelaktionen"}
        @toggle=${this.onMenuToggle} @keydown=${this.onMenuKey}>
        ${selected ? this.renderMenuActions(selected) : nothing}
      </div>
    `;
  }

  private renderForm(targetFlags: readonly ArchiveFlag[]) {
    const draft = this.draft;
    return html`
      <form class="rule-form" @submit=${this.save}>
        <div class="rule-form-grid">
          <label for="rule-name">
            Regelname
            <input id="rule-name" required maxlength="255" ?disabled=${this.saving}
              .value=${draft.name} @input=${this.changeName}>
          </label>
          <label for="rule-target-flag">
            Ziel-Flag
            <select id="rule-target-flag" ?disabled=${this.saving}
              .value=${draft.targetTrash ? TRASH_TARGET : String(draft.targetFlagId ?? "")}
              @change=${this.changeTargetFlag}>
              <option value="">Kein Ziel-Flag</option>
              ${targetFlags.map(flag => html`
                <option value=${flag.id!}>${this.targetName(flag.name, flag.id)}</option>
              `)}
              ${targetFlags.length ? html`<hr>` : nothing}
              <option value=${TRASH_TARGET}>${TRASH_NAME}</option>
            </select>
          </label>
          <label for="rule-account">
            Konto
            <select id="rule-account" ?disabled=${this.saving}
              .value=${draft.accountId === null ? "" : String(draft.accountId)}
              @change=${this.changeAccount}>
              <option value="">Alle Konten</option>
              ${this.accounts.map(account => html`
                <option value=${account.id}>${account.displayName}</option>
              `)}
            </select>
          </label>
        </div>
        <div class="rule-options">
          <label for="rule-enabled">
            <input id="rule-enabled" type="checkbox" .checked=${draft.isEnabled}
              ?disabled=${this.saving} @change=${this.changeEnabled}>
            Aktiv
          </label>
          <label for="rule-mark-as-read">
            <input id="rule-mark-as-read" type="checkbox" .checked=${draft.markAsRead}
              ?disabled=${this.saving} @change=${this.changeMarkAsRead}>
            Als gelesen markieren
          </label>
        </div>
        <div class="rule-conditions-editor">
          ${draft.conditions.map((condition, index) => this.renderCondition(condition, index))}
        </div>
        <div class="rule-form-actions">
          <button type="button" class="secondary-button" ?disabled=${this.saving}
            @click=${this.addCondition}>Bedingung hinzufügen</button>
          <button type="submit" class="secondary-button"
            ?disabled=${this.saving || draft.conditions.length === 0}>
            ${draft.id === undefined ? "Regel speichern" : "Regel aktualisieren"}
          </button>
          ${draft.id === undefined ? nothing : html`
            <button type="button" class="secondary-button" ?disabled=${this.saving}
              @click=${this.resetDraft}>Abbrechen</button>
          `}
        </div>
      </form>
    `;
  }

  private renderCondition(condition: RuleDraft["conditions"][number], index: number) {
    const number = index + 1;
    return html`
      <div class="rule-condition-row">
        <label>
          <span class="sr-only">Feld für Bedingung ${number}</span>
          <select aria-label=${`Feld für Bedingung ${number}`} ?disabled=${this.saving}
            .value=${condition.field} @change=${(event: Event) => this.changeField(index, event)}>
            ${(Object.keys(RULE_FIELD_LABELS) as RuleField[]).map(field => html`
              <option value=${field}>${RULE_FIELD_LABELS[field]}</option>
            `)}
          </select>
        </label>
        <label>
          <span class="sr-only">Operator für Bedingung ${number}</span>
          <select aria-label=${`Operator für Bedingung ${number}`} ?disabled=${this.saving}
            .value=${condition.operator} @change=${(event: Event) => this.changeOperator(index, event)}>
            ${RULE_OPERATORS[condition.field].map(operator => html`
              <option value=${operator}>${RULE_OPERATOR_LABELS[operator]}</option>
            `)}
          </select>
        </label>
        <input aria-label=${`Wert für Bedingung ${number}`} required maxlength="500"
          placeholder=${condition.field === "subject" ? "Text im Betreff" : "name@example.com oder example.com"}
          ?disabled=${this.saving} .value=${condition.value}
          @input=${(event: Event) => this.changeValue(index, event)}>
        ${this.draft.conditions.length > 1 ? html`
          <button type="button" class="secondary-button delete-button" ?disabled=${this.saving}
            aria-label=${`Bedingung ${number} entfernen`}
            @click=${() => this.removeCondition(index)}>Entfernen</button>
        ` : nothing}
      </div>
    `;
  }

  private renderRule(rule: FlagRule) {
    const account = this.accounts.find(candidate => candidate.id === rule.accountId);
    return html`
      <li class="managed-rule" tabindex="0" aria-haspopup="menu" aria-controls="rule-menu"
        aria-expanded=${this.selection?.id === rule.id} aria-keyshortcuts="Shift+F10"
        @click=${(event: MouseEvent) => this.openMenu(event, rule.id)}
        @contextmenu=${(event: MouseEvent) => this.openMenu(event, rule.id)}
        @keydown=${(event: KeyboardEvent) => this.onRuleKey(event, rule.id)}>
        <div class="managed-rule-header">
          <span class="managed-rule-name">${rule.name}</span>
          <span class="managed-rule-meta">${rule.isEnabled ? "Aktiv" : "Deaktiviert"}</span>
          ${rule.targetFlagName ? html`
            <span class="managed-rule-meta">Ziel: ${this.targetName(rule.targetFlagName, rule.targetFlagId)}</span>
          ` : nothing}
          ${rule.markAsRead ? html`<span class="managed-rule-meta">Als gelesen markieren</span>` : nothing}
          <span class="managed-rule-meta">${account?.displayName ?? "Alle Konten"}</span>
        </div>
        <ul class="rule-conditions">
          ${rule.conditions.map(condition => html`<li>${describeCondition(condition)}</li>`)}
        </ul>
      </li>
    `;
  }

  private targetName(name: string, id: number | null) {
    return id !== null && name === TRASH_NAME ? `${name} (Import)` : name;
  }

  private renderMenuActions(rule: FlagRule) {
    return html`
      <button type="button" role="menuitem" tabindex="-1" @click=${() => this.toggleRule(rule)}>
        ${rule.isEnabled ? "Deaktivieren" : "Aktivieren"}
      </button>
      <button type="button" role="menuitem" tabindex="-1" @click=${() => this.executeRule(rule.id)}>Ausführen</button>
      <button type="button" role="menuitem" tabindex="-1" @click=${() => this.editRule(rule)}>Bearbeiten</button>
      <button type="button" role="menuitem" tabindex="-1" class="rule-menu-delete"
        @click=${() => this.deleteRule(rule)}>Löschen</button>
    `;
  }

  private onRuleKey(event: KeyboardEvent, id: number) {
    if (isContextMenuShortcut(event) || event.key === "Enter" || event.key === " ") {
      void this.openMenu(event, id);
    }
  }

  private async openMenu(event: MouseEvent | KeyboardEvent, id: number) {
    event.preventDefault();
    if (this.saving) return;

    const trigger = event.currentTarget as HTMLElement;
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

  private editRule(rule: FlagRule) {
    this.closeMenu();
    this.error = "";
    this.draft = ruleToDraft(rule);
    void this.updateComplete.then(() => this.querySelector<HTMLInputElement>("#rule-name")?.focus());
  }

  private resetDraft() {
    this.error = "";
    this.draft = emptyRuleDraft();
  }

  private changeName(event: Event) {
    this.draft = { ...this.draft, name: (event.currentTarget as HTMLInputElement).value };
  }

  private changeTargetFlag(event: Event) {
    const value = (event.currentTarget as HTMLSelectElement).value;
    const targetTrash = value === TRASH_TARGET;
    this.draft = { ...this.draft, targetFlagId: value && !targetTrash ? Number(value) : null, targetTrash };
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
    this.changeCondition(index, condition => ({
      ...condition,
      field,
      operator: defaultOperator(field)
    }));
  }

  private changeOperator(index: number, event: Event) {
    const operator = (event.currentTarget as HTMLSelectElement).value as RuleDraft["conditions"][number]["operator"];
    this.changeCondition(index, condition => ({ ...condition, operator }));
  }

  private changeValue(index: number, event: Event) {
    const value = (event.currentTarget as HTMLInputElement).value;
    this.changeCondition(index, condition => ({ ...condition, value }));
  }

  private changeCondition(index: number, update: (condition: RuleDraft["conditions"][number]) => RuleDraft["conditions"][number]) {
    this.draft = {
      ...this.draft,
      conditions: this.draft.conditions.map((condition, candidate) => candidate === index ? update(condition) : condition)
    };
  }

  private async save(event: SubmitEvent) {
    event.preventDefault();
    const input = draftToInput(this.draft);
    if (!input) {
      this.error = "Wähle ein Ziel-Flag oder „Als gelesen markieren“.";
      return;
    }

    await this.run(async () => {
      if (this.draft.id === undefined) {
        await archiveApi.createRule(input);
      } else {
        await archiveApi.updateRule(this.draft.id, input);
      }
      this.draft = emptyRuleDraft();
      this.dispatchEvent(new CustomEvent("rules-change"));
    });
  }

  private toggleRule(rule: FlagRule) {
    this.closeMenu();
    const input = { ...ruleToInput(rule), isEnabled: !rule.isEnabled };
    void this.run(async () => {
      await archiveApi.updateRule(rule.id, input);
      if (this.draft.id === rule.id) this.draft = { ...this.draft, isEnabled: input.isEnabled };
      this.dispatchEvent(new CustomEvent("rules-change"));
    });
  }

  private deleteRule(rule: FlagRule) {
    this.closeMenu();
    void this.run(async () => {
      await archiveApi.deleteRule(rule.id);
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
      this.error = error instanceof Error ? error.message : "Die Regel konnte nicht gespeichert werden.";
    } finally {
      this.saving = false;
    }
  }
}
