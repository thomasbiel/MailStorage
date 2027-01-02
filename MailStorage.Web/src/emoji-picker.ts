import { LitElement, html } from "lit";
import { customElement, query, state } from "lit/decorators.js";
import { EMOJI_CATEGORIES, searchEmojiEntries, type EmojiEntry } from "./emoji-data";

@customElement("mail-emoji-picker")
export class EmojiPicker extends LitElement {
  @state() private accessor category = EMOJI_CATEGORIES[0].id;
  @state() private accessor query = "";
  @query(".emoji-picker") private accessor picker!: HTMLElement;
  @query(".emoji-search") private accessor searchInput!: HTMLInputElement;

  protected override createRenderRoot() {
    return this;
  }

  open(anchor: HTMLElement) {
    if (this.picker.matches(":popover-open")) {
      this.close();
      return;
    }

    this.query = "";
    this.picker.showPopover();
    const bounds = anchor.getBoundingClientRect();
    const margin = 8;
    const width = this.picker.offsetWidth;
    const height = this.picker.offsetHeight;
    const left = Math.max(margin, Math.min(bounds.left, window.innerWidth - width - margin));
    const below = bounds.bottom + 6;
    const top = below + height <= window.innerHeight - margin ? below : Math.max(margin, bounds.top - height - 6);
    this.picker.style.left = `${left}px`;
    this.picker.style.top = `${top}px`;
    void this.updateComplete.then(() => this.searchInput?.focus({ preventScroll: true }));
  }

  close() {
    if (this.picker.matches(":popover-open")) this.picker.hidePopover();
  }

  protected override render() {
    const current = EMOJI_CATEGORIES.find((category) => category.id === this.category) ?? EMOJI_CATEGORIES[0];
    const searching = this.query.trim().length > 0;
    const entries = searching ? searchEmojiEntries(this.query) : current.emojis;
    return html`
      <div class="emoji-picker" popover="auto" role="dialog" aria-label="Emoji auswählen">
        <input
          class="emoji-search"
          type="search"
          placeholder="Emojis suchen"
          aria-label="Emojis suchen"
          autocomplete="off"
          .value=${this.query}
          @input=${this.changeQuery}
        />
        <div class="emoji-categories" role="group" aria-label="Emoji-Kategorien">
          ${EMOJI_CATEGORIES.map(
            (category) => html`
              <button
                type="button"
                class="emoji-category"
                aria-label=${category.label}
                aria-pressed=${category.id === current.id}
                title=${category.label}
                @click=${() => this.chooseCategory(category.id)}
              >
                ${category.icon}
              </button>
            `
          )}
        </div>
        ${
          entries.length > 0
            ? html`
                <div class="emoji-grid" role="group" aria-label=${searching ? "Suchergebnisse" : current.label}>
                  ${entries.map((entry) => this.renderEmoji(entry))}
                </div>
              `
            : html`<p class="emoji-empty">Keine Emojis gefunden.</p>`
        }
      </div>
    `;
  }

  private renderEmoji(entry: EmojiEntry) {
    return html`
      <button
        type="button"
        class="emoji-option"
        aria-label=${entry.name}
        title=${entry.name}
        @click=${() => this.choose(entry.emoji)}
      >
        ${entry.emoji}
      </button>
    `;
  }

  private changeQuery(event: Event) {
    this.query = (event.currentTarget as HTMLInputElement).value;
  }

  private chooseCategory(id: string) {
    this.category = id;
    this.query = "";
    void this.updateComplete.then(() => this.searchInput?.focus({ preventScroll: true }));
  }

  private choose(emoji: string) {
    this.dispatchEvent(new CustomEvent<string>("emoji-select", { detail: emoji }));
  }
}
