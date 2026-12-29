import { LitElement, html, nothing } from "lit";
import { customElement, property, query, state } from "lit/decorators.js";
import { keyed } from "lit/directives/keyed.js";
import { repeat } from "lit/directives/repeat.js";
import type { ArchiveAttachment } from "./archive-api";
import { handleContextMenuKey, isContextMenuShortcut, showContextMenu } from "./context-menu";

const fileTypes = [
  { type: "pdf", label: "PDF", extensions: ["pdf"] },
  { type: "archive", label: "ZIP", extensions: ["zip", "7z", "rar", "tar", "gz", "bz2", "xz"] },
  { type: "image", label: "IMG", extensions: ["png", "jpg", "jpeg", "gif", "webp", "svg", "heic", "tif", "tiff", "bmp"] },
  { type: "text", label: "TXT", extensions: ["txt", "md", "log"] },
  { type: "document", label: "DOC", extensions: ["doc", "docx", "odt", "rtf"] },
  { type: "table", label: "XLS", extensions: ["xls", "xlsx", "ods", "csv", "tsv"] },
  { type: "presentation", label: "PPT", extensions: ["ppt", "pptx", "odp", "key"] },
  { type: "audio", label: "AUD", extensions: ["mp3", "wav", "m4a", "ogg", "flac"] },
  { type: "video", label: "VID", extensions: ["mp4", "mov", "mkv", "avi", "webm"] },
  { type: "mail", label: "EML", extensions: ["eml", "msg"] }
];

function renderFileIcon(name: string, fileTypeIconsAvailable: boolean) {
  const dot = name.lastIndexOf(".");
  const extension = dot > 0 ? name.slice(dot + 1).toLowerCase() : "";
  const icon = fileTypes.find(fileType => fileType.extensions.includes(extension));
  const label = /^[a-z0-9]{1,3}$/.test(extension) ? extension.toUpperCase() : icon?.label ?? "···";
  const systemIcon = fileTypeIconsAvailable && /^[a-z0-9_+-]{1,32}$/.test(extension)
    ? `/api/file-type-icons/${encodeURIComponent(extension)}`
    : undefined;

  return html`
    <span class="attachment-icon" data-type=${icon?.type ?? "file"} aria-hidden="true">
      <span class="attachment-icon-fallback">${label}</span>
      ${systemIcon ? keyed(systemIcon, html`
        <img class="attachment-system-icon" src=${systemIcon} alt="" width="16" height="16" hidden
          @load=${(event: Event) => { (event.currentTarget as HTMLImageElement).hidden = false; }}>
      `) : nothing}
    </span>
  `;
}

interface AttachmentSelection {
  file: ArchiveAttachment;
  trigger: HTMLButtonElement;
}

@customElement("mail-attachment-list")
export class AttachmentList extends LitElement {
  @property({ attribute: false }) accessor messageId = 0;
  @property({ attribute: false }) accessor attachments: readonly ArchiveAttachment[] = [];
  @property({ attribute: false }) accessor fileTypeIconsAvailable = false;
  @state() private accessor selection: AttachmentSelection | undefined;
  @query(".attachment-menu") private accessor menu!: HTMLElement;

  protected override createRenderRoot() {
    return this;
  }

  protected override render() {
    const messageUrl = `/api/messages/${this.messageId}`;
    const file = this.selection?.file;
    return html`
      <section class="message-attachments" aria-labelledby="attachment-heading">
        <div class="attachment-heading">
          <h3 id="attachment-heading">Anhänge</h3>
          <a class="secondary-button" href=${`${messageUrl}/attachments.zip`}>Alle als ZIP speichern</a>
        </div>
        <ul class="attachment-list">
          ${repeat(this.attachments, attachment => attachment.id, attachment => this.renderSticker(attachment))}
        </ul>
        <div class="attachment-menu" id="attachment-menu" popover="auto" role="menu"
          aria-label=${file ? `Aktionen für ${file.name}` : "Anhangsaktionen"}
          @toggle=${this.onMenuToggle} @keydown=${this.onMenuKey}>
          ${file ? this.renderActions(`${messageUrl}/attachments/${file.id}`) : nothing}
        </div>
      </section>
    `;
  }

  private renderSticker(file: ArchiveAttachment) {
    return html`
      <li>
        <button type="button" class="attachment-sticker" title=${file.name} aria-haspopup="menu"
          aria-expanded=${this.selection?.file.id === file.id} aria-controls="attachment-menu"
          @click=${(event: MouseEvent) => this.openMenu(event, file)}
          @contextmenu=${(event: MouseEvent) => this.openMenu(event, file)}
          @keydown=${(event: KeyboardEvent) => this.onStickerKey(event, file)}>
          ${renderFileIcon(file.name, this.fileTypeIconsAvailable)}
          <span class="attachment-name">${file.name}</span>
        </button>
      </li>
    `;
  }

  private renderActions(url: string) {
    return html`
      <a role="menuitem" tabindex="-1" href=${url} target="_blank" rel="noopener noreferrer"
        @click=${this.closeMenu}>Öffnen</a>
      <a role="menuitem" tabindex="-1" href=${`${url}?download=true`} @click=${this.closeMenu}>Speichern</a>
    `;
  }

  private onStickerKey(event: KeyboardEvent, file: ArchiveAttachment) {
    if (isContextMenuShortcut(event)) {
      void this.openMenu(event, file);
    }
  }

  private async openMenu(event: MouseEvent | KeyboardEvent, file: ArchiveAttachment) {
    event.preventDefault();
    const trigger = event.currentTarget as HTMLButtonElement;
    const selection = { file, trigger };
    this.selection = selection;
    await this.updateComplete;
    if (this.selection !== selection || !trigger.isConnected) return;

    showContextMenu(this.menu, trigger, event);
  }

  private onMenuToggle(event: ToggleEvent) {
    if (event.newState === "closed" && !this.menu.matches(":popover-open")) {
      this.selection = undefined;
    }
  }

  private closeMenu() {
    this.menu.hidePopover();
    this.selection?.trigger.focus({ preventScroll: true });
    this.selection = undefined;
  }

  private onMenuKey(event: KeyboardEvent) {
    handleContextMenuKey(event, () => this.closeMenu());
  }
}
