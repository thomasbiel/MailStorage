export const MAX_COMPOSE_ATTACHMENTS = 20;
export const MAX_COMPOSE_ATTACHMENT_BYTES = 10 * 1024 * 1024;
export const MAX_COMPOSE_TOTAL_BYTES = 20 * 1024 * 1024;

export interface ComposeFileInfo {
  name: string;
  size: number;
}

export function validateComposeFiles(
  files: readonly ComposeFileInfo[],
  existingCount: number,
  existingBytes: number
): string | undefined {
  if (existingCount + files.length > MAX_COMPOSE_ATTACHMENTS) {
    return `Eine Mail kann höchstens ${MAX_COMPOSE_ATTACHMENTS} Anhänge enthalten.`;
  }

  let totalBytes = existingBytes;
  for (const file of files) {
    if (file.size > MAX_COMPOSE_ATTACHMENT_BYTES) {
      return `Der Anhang „${file.name}“ ist zu groß.`;
    }
    totalBytes += file.size;
  }

  return totalBytes > MAX_COMPOSE_TOTAL_BYTES ? "Die Anhänge sind zusammen zu groß." : undefined;
}

export function readFileAsBase64(file: Blob): Promise<string> {
  return new Promise((resolve, reject) => {
    const reader = new FileReader();
    reader.onload = () => {
      const result = typeof reader.result === "string" ? reader.result : "";
      const separator = result.indexOf(",");
      resolve(separator < 0 ? "" : result.slice(separator + 1));
    };
    reader.onerror = () => reject(reader.error ?? new Error("Die Datei konnte nicht gelesen werden."));
    reader.readAsDataURL(file);
  });
}
