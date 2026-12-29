import { LitElement, html, nothing } from "lit";
import { customElement, property, state } from "lit/decorators.js";
import { archiveApi, type ArchiveFlag } from "./archive-api";
import { INBOX_FLAG_NAME } from "./archive-state";

export interface FlagChange {
  previous?: string;
  name?: string;
  trash?: boolean;
}

interface FlagMenu {
  flag: ArchiveFlag;
  id: number;
  anchor: HTMLElement;
}

@customElement("mail-flag-manager")
export class FlagManager extends LitElement {
  @property({ attribute: false }) accessor flags: readonly ArchiveFlag[] = [];
  @state() private accessor editing: number | undefined;
  @state() private accessor confirming: number | undefined;
  @state() private accessor dissolving: number | undefined;
  @state() private accessor menu: FlagMenu | undefined;
  @state() private accessor saving = false;
  @state() private accessor error = "";

  protected override createRenderRoot() {
    return this;
  }

  override connectedCallback() {
    super.connectedCallback();
    window.addEventListener("pointerdown", this.closeOutsideMenu);
  }

  override disconnectedCallback() {
    window.removeEventListener("pointerdown", this.closeOutsideMenu);
    super.disconnectedCallback();
  }

  protected override render() {
    return html`
      <form class="flag-editor" @submit=${this.create}>
        <label for="new-flag">Neues Flag</label>
        <input id="new-flag" name="name" required maxlength="255" ?disabled=${this.saving}>
        <button type="submit" class="secondary-button" ?disabled=${this.saving}>Anlegen</button>
      </form>
      ${this.error ? html`<p class="flag-manager-error" role="alert">${this.error}</p>` : nothing}
      <ul class="managed-flags">
        ${this.flags.map(flag => flag.id === null || flag.name === INBOX_FLAG_NAME ? nothing : this.renderFlag(flag, flag.id))}
      </ul>
      ${this.menu ? this.renderMenu(this.menu) : nothing}
    `;
  }

  private renderFlag(flag: ArchiveFlag, id: number) {
    return html`
      <li class="managed-flag">
        ${this.editing === id ? html`
          <form class="flag-form-controls" @submit=${(event: SubmitEvent) => this.rename(event, flag, id)}>
            <label class="sr-only" for="edit-flag">Name für ${flag.name}</label>
            <input id="edit-flag" name="name" required maxlength="255" .value=${flag.name} ?disabled=${this.saving}>
            <button type="submit" class="secondary-button" ?disabled=${this.saving}>Speichern</button>
            <button type="button" class="secondary-button" ?disabled=${this.saving}
              @click=${() => { this.editing = undefined; }}>Abbrechen</button>
          </form>
        ` : html`
          <div class="managed-flag-row" tabindex="0" aria-haspopup="menu" aria-label=${flag.name}
            @contextmenu=${(event: MouseEvent) => this.openContextMenu(event, flag, id)}
            @keydown=${(event: KeyboardEvent) => this.openKeyboardMenu(event, flag, id)}>
            <span class="managed-flag-name">${flag.name}</span>
            <span class="managed-flag-count">${flag.count.toLocaleString("de-DE")} Mails</span>
          </div>
          ${this.dissolving === id ? this.renderDissolveForm(flag, id) : nothing}
          ${this.confirming === id ? html`
            <div class="flag-removal">
              <span>Flag „${flag.name}“ von allen Mails entfernen? Die Mails bleiben erhalten.</span>
              <div class="flag-form-controls">
                <button type="button" class="secondary-button delete-button" ?disabled=${this.saving}
                  @click=${() => this.removeFlag(flag, id)}>Flag entfernen</button>
                <button type="button" class="secondary-button" ?disabled=${this.saving}
                  @click=${() => { this.confirming = undefined; }}>Abbrechen</button>
              </div>
            </div>
          ` : nothing}
        `}
      </li>
    `;
  }

  private renderMenu({ flag, id }: FlagMenu) {
    return html`
      <div class="flag-menu" role="menu" aria-label=${`Aktionen für ${flag.name}`} @keydown=${this.onMenuKey}>
        <button type="button" role="menuitem" @click=${() => this.beginRename(id)}>Umbenennen</button>
        <button type="button" role="menuitem" @click=${() => this.beginDissolve(id)}>Auflösen</button>
        <button type="button" role="menuitem" class="flag-menu-delete"
          @click=${() => this.confirmRemoval(id)}>Entfernen</button>
      </div>
    `;
  }

  private renderDissolveForm(flag: ArchiveFlag, id: number) {
    return html`
      <form class="flag-removal" @submit=${(event: SubmitEvent) => this.dissolveFlag(event, flag, id)}>
        <span>Alle Mails aus „${flag.name}“ zum gewählten Ziel übertragen und das Flag auflösen.</span>
        <div class="flag-form-controls">
          <label for="dissolve-target">Ziel</label>
          <select id="dissolve-target" name="target" required ?disabled=${this.saving}>
            <option value="" selected disabled hidden>Ziel wählen</option>
            ${this.flags.filter(other => other.id !== id).map(other => html`
              ${other.isTrash ? html`<hr>` : nothing}
              <option value=${this.dissolveTargetValue(other)}>${other.name}</option>
            `)}
          </select>
          <button type="submit" class="secondary-button" ?disabled=${this.saving}>Flag auflösen</button>
          <button type="button" class="secondary-button" ?disabled=${this.saving}
            @click=${() => { this.dissolving = undefined; }}>Abbrechen</button>
        </div>
      </form>
    `;
  }

  private openContextMenu(event: MouseEvent, flag: ArchiveFlag, id: number) {
    event.preventDefault();
    this.openMenu(flag, id, event.currentTarget as HTMLElement, event.clientX, event.clientY);
  }

  private openKeyboardMenu(event: KeyboardEvent, flag: ArchiveFlag, id: number) {
    if (event.key !== "ContextMenu" && !(event.shiftKey && event.key === "F10")) return;

    event.preventDefault();
    const anchor = event.currentTarget as HTMLElement;
    const bounds = anchor.getBoundingClientRect();
    this.openMenu(flag, id, anchor, bounds.left + 12, bounds.bottom);
  }

  private openMenu(flag: ArchiveFlag, id: number, anchor: HTMLElement, x: number, y: number) {
    if (this.saving) return;

    const selection = { flag, id, anchor };
    this.menu = selection;
    void this.updateComplete.then(() => {
      if (this.menu !== selection) return;

      const popup = this.querySelector<HTMLElement>(".flag-menu");
      if (popup) {
        popup.style.left = `${Math.max(4, Math.min(x, window.innerWidth - popup.offsetWidth - 4))}px`;
        popup.style.top = `${Math.max(4, Math.min(y, window.innerHeight - popup.offsetHeight - 4))}px`;
        popup.style.visibility = "visible";
        popup.querySelector<HTMLButtonElement>("button")?.focus();
      }
    });
  }

  private readonly closeOutsideMenu = (event: PointerEvent) => {
    if (this.menu && event.target instanceof Node && !this.querySelector(".flag-menu")?.contains(event.target)) {
      this.menu = undefined;
    }
  };

  private onMenuKey(event: KeyboardEvent) {
    if (event.key === "Escape" || event.key === "Tab") {
      if (event.key === "Escape") event.preventDefault();
      this.menu?.anchor.focus();
      this.menu = undefined;
      return;
    }

    if (event.key !== "ArrowDown" && event.key !== "ArrowUp") return;

    event.preventDefault();
    const choices = Array.from((event.currentTarget as HTMLElement)
      .querySelectorAll<HTMLButtonElement>("button:not(:disabled)"));
    const index = choices.indexOf(document.activeElement as HTMLButtonElement);
    const next = index + (event.key === "ArrowDown" ? 1 : -1);
    choices[(next + choices.length) % choices.length]?.focus();
  }

  private beginRename(id: number) {
    this.menu = undefined;
    this.error = "";
    this.confirming = undefined;
    this.dissolving = undefined;
    this.editing = id;
    void this.updateComplete.then(() => this.querySelector<HTMLInputElement>("#edit-flag")?.focus());
  }

  private confirmRemoval(id: number) {
    this.menu = undefined;
    this.error = "";
    this.editing = undefined;
    this.dissolving = undefined;
    this.confirming = id;
  }

  private beginDissolve(id: number) {
    this.menu = undefined;
    this.error = "";
    this.editing = undefined;
    this.confirming = undefined;
    this.dissolving = id;
    void this.updateComplete.then(() => this.querySelector<HTMLSelectElement>("#dissolve-target")?.focus());
  }

  private async create(event: SubmitEvent) {
    event.preventDefault();
    const form = event.currentTarget as HTMLFormElement;
    const name = this.readName(form);
    if (await this.save(() => archiveApi.createFlag(name), { name })) {
      form.reset();
    }
  }

  private rename(event: SubmitEvent, flag: ArchiveFlag, id: number) {
    event.preventDefault();
    const name = this.readName(event.currentTarget as HTMLFormElement);
    void this.save(() => archiveApi.renameFlag(id, name), { previous: flag.name, name });
  }

  private removeFlag(flag: ArchiveFlag, id: number) {
    void this.save(() => archiveApi.deleteFlag(id), { previous: flag.name });
  }

  private dissolveFlag(event: SubmitEvent, flag: ArchiveFlag, id: number) {
    event.preventDefault();
    const value = new FormData(event.currentTarget as HTMLFormElement).get("target");
    const target = this.flags.find(other => other.id !== id && this.dissolveTargetValue(other) === value);
    if (target) {
      const { id: targetId, name, isTrash: trash } = target;
      void this.save(() => archiveApi.dissolveFlag(id, targetId), { previous: flag.name, name, trash });
    }
  }

  private dissolveTargetValue(flag: ArchiveFlag) {
    return flag.id === null ? "trash" : String(flag.id);
  }

  private readName(form: HTMLFormElement) {
    return String(new FormData(form).get("name") ?? "").trim();
  }

  private async save(action: () => Promise<void>, change: FlagChange) {
    if (this.saving) return false;

    this.saving = true;
    this.error = "";
    try {
      await action();
      this.editing = undefined;
      this.confirming = undefined;
      this.dissolving = undefined;
      this.dispatchEvent(new CustomEvent<FlagChange>("flags-change", { detail: change }));
      return true;
    } catch (error) {
      this.error = error instanceof Error ? error.message : "Das Flag konnte nicht gespeichert werden.";
      return false;
    } finally {
      this.saving = false;
    }
  }
}
