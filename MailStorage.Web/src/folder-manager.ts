import { LitElement, html, nothing } from "lit";
import { customElement, property, query, state } from "lit/decorators.js";
import { repeat } from "lit/directives/repeat.js";
import { archiveApi, type ArchiveFolder } from "./archive-api";
import { handleContextMenuKey, showContextMenu } from "./context-menu";
import { errorMessage } from "./error-message";
import { describeRetentionDays, formatRetentionDays, MAX_RETENTION_DAYS, parseRetentionDays } from "./folder-retention";
import { sortByName } from "./name-order";

export interface FolderChange {
  removedId?: number;
  targetId?: number;
}

@customElement("mail-folder-manager")
export class FolderManager extends LitElement {
  @property({ attribute: false }) accessor folders: readonly ArchiveFolder[] = [];
  @state() private accessor editing: number | undefined;
  @state() private accessor confirming: number | undefined;
  @state() private accessor dissolving: number | undefined;
  @state() private accessor saving = false;
  @state() private accessor error = "";
  @state() private accessor selection: { id: number; trigger: HTMLButtonElement } | undefined;
  @state() private accessor retentionFolder: ArchiveFolder | undefined;
  @state() private accessor retentionValue = "";
  @state() private accessor retentionError = "";
  @query(".folder-menu") private accessor menu!: HTMLElement;
  @query(".retention-dialog") private accessor retentionDialog!: HTMLDialogElement;

  protected override createRenderRoot() {
    return this;
  }

  protected override render() {
    const selected = this.folders.find((folder) => folder.id === this.selection?.id);
    const sortedFolders = sortByName(this.folders);
    return html`
      <form class="folder-editor" @submit=${this.create}>
        <label for="new-folder">Neuer Ordner</label>
        <input id="new-folder" name="name" required maxlength="255" ?disabled=${this.saving} />
        <button type="submit" class="secondary-button" ?disabled=${this.saving}>Anlegen</button>
      </form>
      ${this.error ? html`<p class="folder-manager-error" role="alert">${this.error}</p>` : nothing}
      <div class="managed-folder-table-wrapper">
        <table class="managed-folder-table" aria-label="Ordner verwalten">
          <thead>
            <tr>
              <th scope="col" aria-sort="ascending">Name</th>
              <th scope="col">Anzahl</th>
              <th scope="col">Altersgrenze</th>
              <th scope="col">Aktionen</th>
            </tr>
          </thead>
          <tbody>
            ${repeat(
              sortedFolders,
              (folder) => folder.id,
              (folder, index) => this.renderFolder(folder, index)
            )}
          </tbody>
        </table>
      </div>
      <div
        class="folder-menu"
        id="folder-menu"
        popover="auto"
        role="menu"
        aria-label=${selected ? `Aktionen für ${selected.name}` : "Ordneraktionen"}
        @toggle=${this.onMenuToggle}
        @keydown=${this.onMenuKey}
      >
        ${selected ? this.renderMenuActions(selected) : nothing}
      </div>
      <dialog class="retention-dialog" aria-labelledby="retention-dialog-title" @close=${this.onDialogClose}>
        ${this.retentionFolder ? this.renderRetentionDialog(this.retentionFolder) : nothing}
      </dialog>
    `;
  }

  private renderFolder(folder: ArchiveFolder, index: number) {
    const id = folder.id;
    if (this.editing === id) {
      return html`
        <tr
          class="managed-folder"
          ?data-striped=${index % 2 === 1}
          ?data-active=${this.selection?.id === id || this.confirming === id || this.dissolving === id}
        >
          <td colspan="4">
            <form class="folder-form-controls" @submit=${(event: SubmitEvent) => this.rename(event, id)}>
              <label class="sr-only" for="edit-folder">Name für ${folder.name}</label>
              <input
                id="edit-folder"
                name="name"
                required
                maxlength="255"
                .value=${folder.name}
                ?disabled=${this.saving}
              />
              <button type="submit" class="secondary-button" ?disabled=${this.saving}>Speichern</button>
              <button
                type="button"
                class="secondary-button"
                ?disabled=${this.saving}
                @click=${() => {
                  this.editing = undefined;
                }}
              >
                Abbrechen
              </button>
            </form>
          </td>
        </tr>
      `;
    }

    return html`
      <tr
        class="managed-folder"
        ?data-striped=${index % 2 === 1}
        ?data-active=${this.selection?.id === id || this.confirming === id || this.dissolving === id}
      >
        <td class="managed-folder-name-cell">
          <span class="managed-folder-name">${folder.name}</span>
        </td>
        <td class="managed-folder-count">${folder.count.toLocaleString("de-DE")} Mails</td>
        <td class="managed-folder-retention">${describeRetentionDays(folder.retentionDays)}</td>
        <td class="managed-folder-actions">
          <button
            type="button"
            class="secondary-button folder-menu-trigger"
            popovertarget="folder-menu"
            aria-label=${`Aktionen für ${folder.name}`}
            aria-haspopup="menu"
            aria-controls="folder-menu"
            aria-expanded=${this.selection?.id === folder.id}
            ?disabled=${this.saving}
            @click=${(event: MouseEvent) => this.toggleMenu(event, folder.id)}
          >
            Aktionen
          </button>
        </td>
      </tr>
      ${
        this.dissolving === id
          ? html`
              <tr class="managed-folder-detail">
                <td colspan="4">${this.renderDissolveForm(folder, id)}</td>
              </tr>
            `
          : nothing
      }
      ${
        this.confirming === id
          ? html`
              <tr class="managed-folder-detail">
                <td colspan="4">
                  <div class="folder-removal">
                    <span>Ordner „${folder.name}“ entfernen und seine Mails in die Inbox verschieben?</span>
                    <div class="folder-form-controls">
                      <button
                        type="button"
                        class="secondary-button delete-button"
                        ?disabled=${this.saving}
                        @click=${() => this.removeFolder(id)}
                      >
                        Ordner entfernen
                      </button>
                      <button
                        type="button"
                        class="secondary-button"
                        ?disabled=${this.saving}
                        @click=${() => {
                          this.confirming = undefined;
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

  private renderMenuActions(folder: ArchiveFolder) {
    return html`
      <button type="button" role="menuitem" tabindex="-1" @click=${() => this.openRetentionDialog(folder)}>
        Altersgrenze setzen
      </button>
      ${
        folder.type !== "custom"
          ? nothing
          : html`
              <button type="button" role="menuitem" tabindex="-1" @click=${() => this.beginRename(folder.id)}>
                Umbenennen
              </button>
              <button type="button" role="menuitem" tabindex="-1" @click=${() => this.beginDissolve(folder.id)}>
                Auflösen
              </button>
              <button
                type="button"
                role="menuitem"
                tabindex="-1"
                class="folder-menu-delete"
                @click=${() => this.confirmRemoval(folder.id)}
              >
                Entfernen
              </button>
            `
      }
    `;
  }

  private renderRetentionDialog(folder: ArchiveFolder) {
    return html`
      <h2 id="retention-dialog-title">Altersgrenze für ${folder.name}</h2>
      <form class="retention-dialog-form" @submit=${this.submitRetention}>
        <label for="retention-value">
          Alter in Tagen
          <input
            id="retention-value"
            name="retention"
            type="text"
            inputmode="numeric"
            pattern="[0-9]*"
            maxlength="5"
            autocomplete="off"
            placeholder="Unbegrenzt"
            ?disabled=${this.saving}
            .value=${this.retentionValue}
            @input=${this.changeRetentionValue}
          />
        </label>
        <p class="retention-hint">Leer lassen für keine Altersgrenze. Maximal ${MAX_RETENTION_DAYS} Tage.</p>
        <div class="retention-quick" role="group" aria-label="Schnellwahl">
          <button
            type="button"
            class="secondary-button"
            ?disabled=${this.saving}
            @click=${() => this.chooseRetention(30)}
          >
            30 Tage
          </button>
          <button
            type="button"
            class="secondary-button"
            ?disabled=${this.saving}
            @click=${() => this.chooseRetention(90)}
          >
            90 Tage
          </button>
          <button
            type="button"
            class="secondary-button"
            ?disabled=${this.saving}
            @click=${() => this.chooseRetention(365)}
          >
            1 Jahr
          </button>
        </div>
        ${this.retentionError ? html`<p class="folder-manager-error" role="alert">${this.retentionError}</p>` : nothing}
        <div class="folder-form-controls">
          <button type="submit" class="secondary-button" ?disabled=${this.saving}>Übernehmen</button>
          <button type="button" class="secondary-button" ?disabled=${this.saving} @click=${this.closeRetentionDialog}>
            Abbrechen
          </button>
        </div>
      </form>
    `;
  }

  private renderDissolveForm(folder: ArchiveFolder, id: number) {
    return html`
      <form class="folder-removal" @submit=${(event: SubmitEvent) => this.dissolveFolder(event, id)}>
        <span>Alle Mails aus „${folder.name}“ in den Zielordner verschieben und den bisherigen Ordner auflösen.</span>
        <div class="folder-form-controls">
          <label for="dissolve-target">Ziel</label>
          <select id="dissolve-target" name="target" required ?disabled=${this.saving}>
            <option value="" selected disabled hidden>Ziel wählen</option>
            ${this.folders
              .filter((other) => other.id !== id)
              .map(
                (other) => html`
                  ${other.type === "trash" ? html`<hr />` : nothing}
                  <option value=${String(other.id)}>${other.name}</option>
                `
              )}
          </select>
          <button type="submit" class="secondary-button" ?disabled=${this.saving}>Ordner auflösen</button>
          <button
            type="button"
            class="secondary-button"
            ?disabled=${this.saving}
            @click=${() => {
              this.dissolving = undefined;
            }}
          >
            Abbrechen
          </button>
        </div>
      </form>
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
    if (this.menu.matches(":popover-open")) this.menu.hidePopover();
    this.selection?.trigger.focus({ preventScroll: true });
    this.selection = undefined;
  }

  private beginRename(id: number) {
    this.closeMenu();
    this.error = "";
    this.confirming = undefined;
    this.dissolving = undefined;
    this.editing = id;
    void this.updateComplete.then(() => this.querySelector<HTMLInputElement>("#edit-folder")?.focus());
  }

  private confirmRemoval(id: number) {
    this.closeMenu();
    this.error = "";
    this.editing = undefined;
    this.dissolving = undefined;
    this.confirming = id;
  }

  private beginDissolve(id: number) {
    this.closeMenu();
    this.error = "";
    this.editing = undefined;
    this.confirming = undefined;
    this.dissolving = id;
    void this.updateComplete.then(() => this.querySelector<HTMLSelectElement>("#dissolve-target")?.focus());
  }

  private async openRetentionDialog(folder: ArchiveFolder) {
    this.closeMenu();
    this.error = "";
    this.retentionFolder = folder;
    this.retentionValue = formatRetentionDays(folder.retentionDays);
    this.retentionError = "";
    await this.updateComplete;
    if (!this.retentionDialog.open) this.retentionDialog.showModal();
    const input = this.querySelector<HTMLInputElement>("#retention-value");
    input?.focus();
    input?.select();
  }

  private onDialogClose() {
    this.retentionFolder = undefined;
    this.retentionValue = "";
    this.retentionError = "";
  }

  private closeRetentionDialog() {
    if (this.retentionDialog.open) {
      this.retentionDialog.close();
    } else {
      this.onDialogClose();
    }
  }

  private chooseRetention(days: number) {
    this.retentionValue = String(days);
    this.retentionError = "";
  }

  private changeRetentionValue(event: InputEvent) {
    const input = event.currentTarget as HTMLInputElement;
    const digits = input.value.replace(/\D/g, "").slice(0, 5);
    this.retentionValue = digits;
    if (input.value !== digits) input.value = digits;
    this.retentionError = "";
  }

  private async submitRetention(event: SubmitEvent) {
    event.preventDefault();
    const folder = this.retentionFolder;
    if (!folder || this.saving) return;

    const retentionDays = parseRetentionDays(this.retentionValue);
    if (retentionDays === undefined) {
      this.retentionError = "Die Altersgrenze muss eine ganze Zahl zwischen 1 und 36500 Tagen sein.";
      return;
    }

    this.saving = true;
    this.retentionError = "";
    try {
      await archiveApi.saveFolderRetention(folder.id, retentionDays);
      this.closeRetentionDialog();
      this.dispatchEvent(new CustomEvent<FolderChange>("folders-change", { detail: {} }));
    } catch (error) {
      this.retentionError = errorMessage(error, "Die Altersgrenze konnte nicht gespeichert werden.");
    } finally {
      this.saving = false;
    }
  }

  private async create(event: SubmitEvent) {
    event.preventDefault();
    const form = event.currentTarget as HTMLFormElement;
    const name = this.readName(form);
    if (await this.save(() => archiveApi.createFolder(name))) {
      form.reset();
    }
  }

  private rename(event: SubmitEvent, id: number) {
    event.preventDefault();
    const name = this.readName(event.currentTarget as HTMLFormElement);
    void this.save(() => archiveApi.renameFolder(id, name));
  }

  private removeFolder(id: number) {
    void this.save(() => archiveApi.deleteFolder(id), { removedId: id });
  }

  private dissolveFolder(event: SubmitEvent, id: number) {
    event.preventDefault();
    const value = new FormData(event.currentTarget as HTMLFormElement).get("target");
    const target = this.folders.find((other) => other.id !== id && String(other.id) === value);
    if (target) {
      const targetId = target.id;
      void this.save(() => archiveApi.dissolveFolder(id, targetId), { removedId: id, targetId });
    }
  }

  private readName(form: HTMLFormElement) {
    return String(new FormData(form).get("name") ?? "").trim();
  }

  private async save(action: () => Promise<void>, change: FolderChange = {}) {
    if (this.saving) return false;

    this.saving = true;
    this.error = "";
    try {
      await action();
      this.editing = undefined;
      this.confirming = undefined;
      this.dissolving = undefined;
      this.dispatchEvent(new CustomEvent<FolderChange>("folders-change", { detail: change }));
      return true;
    } catch (error) {
      this.error = errorMessage(error, "Der Ordner konnte nicht gespeichert werden.");
      return false;
    } finally {
      this.saving = false;
    }
  }
}
