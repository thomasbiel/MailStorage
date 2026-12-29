import { expect, it } from "vitest";
import { splitMessageLinks } from "./message-links";

it("keeps sentence punctuation and balanced URL parentheses", () => {
  expect(splitMessageLinks("Termin (https://example.test/a_(b)).")).toEqual([
    { text: "Termin (" },
    { text: "https://example.test/a_(b)", href: "https://example.test/a_(b)" },
    { text: ")." }
  ]);
});

it("leaves other URI schemes as text and recognizes web or mail links", () => {
  expect(splitMessageLinks("javascript:alert(1) www.example.test, mailto:test@example.test")).toEqual([
    { text: "javascript:alert(1) " },
    { text: "www.example.test", href: "https://www.example.test/" },
    { text: ", " },
    { text: "mailto:test@example.test", href: "mailto:test@example.test" }
  ]);
});
