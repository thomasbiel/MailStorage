interface TextPart {
  text: string;
  href?: string;
}

export function splitMessageLinks(body: string): TextPart[] {
  const parts: TextPart[] = [];
  let offset = 0;
  const candidates = body.matchAll(/\b(?:https?:\/\/|mailto:|www\.)[^\s<>"'«»“”]+/giu);
  for (const match of candidates) {
    const text = trimLink(match[0]);
    const href = parseLink(text);
    if (!href) {
      continue;
    }

    const start = match.index;
    if (start > offset) {
      parts.push({ text: body.slice(offset, start) });
    }
    parts.push({ text, href });
    offset = start + text.length;
  }

  if (offset < body.length) {
    parts.push({ text: body.slice(offset) });
  }
  return parts;
}

function trimLink(candidate: string): string {
  let text = candidate.replace(/[.,;:!?]+$/u, "");
  const openings = text.split("(").length - 1;
  let closings = text.split(")").length - 1;
  while (text.endsWith(")") && closings > openings) {
    text = text.slice(0, -1);
    closings--;
  }
  return text;
}

function parseLink(text: string): string | undefined {
  try {
    const url = new URL(/^www\./iu.test(text) ? `https://${text}` : text);
    if (url.protocol === "https:" || url.protocol === "http:" || url.protocol === "mailto:") {
      return url.href;
    }
  } catch {
    return undefined;
  }
  return undefined;
}
