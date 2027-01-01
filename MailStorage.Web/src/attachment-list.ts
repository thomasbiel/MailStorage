import { LitElement, html, nothing } from "lit";
import { customElement, property, query, state } from "lit/decorators.js";
import { keyed } from "lit/directives/keyed.js";
import type { ArchiveAttachment } from "./archive-api";
import { dismissOnOutsideClick, handleContextMenuKey, showContextMenu } from "./context-menu";
import { attachmentIcon } from "./icons";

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
  const label = /^[a-z0-9]{1,3}$/.test(extension) ? extension.toUpperCase() : icon?.label ?? "???";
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

@customElement("mail-attachment-list")
export class AttachmentList extends LitElement {
  @property({ attribute: false }) accessor messageId = 0;
  @property({ attribute: false }) accessor attachments: readonly ArchiveAttachment[] = [];
  @property({ attribute: false }) accessor fileTypeIconsAvailable = false;
  @state() private accessor open = false;
  @query(".attachment-menu") private accessor menu!: HTMLElement;
  private dismissMenu?: () => void;

  protected override createRenderRoot() {
    return this;
  }

  override disconnectedCallback() {
    this.dismissMenu?.();
    this.dismissMenu = undefined;
    super.disconnectedCallback();
  }

  protected override render() {
    const messageUrl = `/api/messages/${this.messageId}`;
    return html`
      <button type="button" class="secondary-button detail-action icon-button attachment-trigger"
        title="Anhänge" aria-label="Anhänge" aria-haspopup="menu" aria-expanded=${this.open}
        aria-controls="attachment-menu" popovertarget="attachment-menu">
        ${attachmentIcon}
      </button>
      <div class="attachment-menu" id="attachment-menu" popover="auto" role="menu" aria-label="Anhänge"
        @toggle=${this.onMenuToggle} @keydown=${this.onMenuKey}>
        ${this.attachments.map(file => html`
          <a role="menuitem" tabindex="-1" class="attachment-menu-item"
            href=${`${messageUrl}/attachments/${file.id}`} target="_blank" rel="noopener noreferrer"
            title=${file.name} @click=${this.closeMenu}>
            ${renderFileIcon(file.name, this.fileTypeIconsAvailable)}
            <span class="attachment-name">${file.name}</span>
          </a>
        `)}
        <hr class="attachment-menu-separator">
        <a role="menuitem" tabindex="-1" class="attachment-menu-all"
          href=${`${messageUrl}/attachments.zip`} @click=${this.closeMenu}>Alle als ZIP speichern</a>
      </div>
    `;
  }

  private onMenuToggle(event: ToggleEvent) {
    if (event.newState === "closed") {
      this.open = false;
      this.dismissMenu?.();
      this.dismissMenu = undefined;
      return;
    }

    this.open = true;
    const trigger = this.querySelector<HTMLElement>(".attachment-trigger");
    if (trigger) {
      this.dismissMenu?.();
      this.dismissMenu = dismissOnOutsideClick(this.menu, trigger, this.closeMenu);
      showContextMenu(this.menu, trigger, new MouseEvent("click"), "end");
    }
  }

  private closeMenu = () => {
    this.dismissMenu?.();
    this.dismissMenu = undefined;
    this.menu.hidePopover();
    this.open = false;
    this.querySelector<HTMLElement>(".attachment-trigger")?.focus({ preventScroll: true });
  };

  private onMenuKey(event: KeyboardEvent) {
    handleContextMenuKey(event, this.closeMenu);
  }
}
