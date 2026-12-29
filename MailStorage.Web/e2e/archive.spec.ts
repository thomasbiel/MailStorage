import { expect, test, type Page } from "@playwright/test";
import type { ArchiveMessage, FlagRule, FlagRuleInput } from "../src/archive-api";

function folder(page: Page, name: string) {
  return page.locator(".flag-button").filter({ has: page.getByText(name, { exact: true }) });
}

const testAttachments = [
  "Hinweise.txt", "Archiv.zip", "Rechnung.pdf", "Foto.jpg", "Plan.xlsx", "Entwurf.docx",
  "Vortrag.pptx", "Nachricht.eml", "Audio.mp3", "Auswertung-mit-einem-laengeren-Dateinamen.csv"
].map((name, index) => ({ id: index + 1, name }));
const testFileIcon = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAAf8/9hAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAWSURBVDhPY2Bg+P+fYRSMglEwChgYABVvAf8QZLR7AAAAAElFTkSuQmCC",
  "base64"
);

test.beforeEach(async ({ page }) => {
  const messages: ArchiveMessage[] = [
    { id: 1, subject: "Garten Plan", sender: "Ada", receivedAt: "2025-03-01T10:00:00Z", isRead: false, sizeBytes: 2400 },
    { id: 2, subject: "Regal", sender: "Emil", receivedAt: "2025-03-03T10:00:00Z", isRead: true, sizeBytes: 800 },
    { id: 3, subject: "Garten Markt", sender: "Kim", receivedAt: "2025-03-02T10:00:00Z", isRead: false, sizeBytes: null }
  ];
  const flags = new Map([
    ["Inbox", new Set([1, 2, 3])],
    ["Haus", new Set([1, 2])],
    ["Ebay", new Set([3])]
  ]);
  const flagIds = new Map([["Haus", 1], ["Ebay", 2], ["Inbox", 3]]);
  let flagOrder = [3, 1, 2];
  let nextFlagId = 4;
  const rules: FlagRule[] = [];
  let nextRuleId = 1;
  const accounts = [{ id: 1, displayName: "Privat", accountType: "pop3", lastFetchAt: null, lastFetchStatus: null }];
  const trash = new Set<number>();
  const hasFlag = (id: number, flag: string) => flags.get(flag)?.has(id) ||
    (flag === "Inbox" && ![...flags.values()].some(messages => messages.has(id)));
  const flagCounts = (members: ArchiveMessage[]) => ({
    count: members.length,
    unreadCount: members.filter(message => !message.isRead).length
  });
  const ruleTargetName = (input: FlagRuleInput) => input.targetTrash ? "Papierkorb"
    : [...flagIds].find(([, id]) => id === input.targetFlagId)?.[0] ?? null;

  await page.context().route("**/api/**", async route => {
    const url = new URL(route.request().url());
    if (url.pathname === "/api/flags" && route.request().method() === "GET") {
      await route.fulfill({
        json: [
          ...[...flags].sort(([left], [right]) => flagOrder.indexOf(flagIds.get(left)!) -
            flagOrder.indexOf(flagIds.get(right)!)).map(([name]) => ({
            name, ...flagCounts(messages.filter(({ id }) => !trash.has(id) && hasFlag(id, name))),
            isTrash: false, id: flagIds.get(name)
          })),
          { name: "Papierkorb", ...flagCounts(messages.filter(({ id }) => trash.has(id))), isTrash: true, id: null }
        ]
      });
      return;
    }

    if (url.pathname === "/api/accounts" && route.request().method() === "GET") {
      await route.fulfill({ json: accounts });
      return;
    }

    if (url.pathname === "/api/rules" && route.request().method() === "GET") {
      await route.fulfill({ json: rules });
      return;
    }

    if (url.pathname === "/api/rules" && route.request().method() === "POST") {
      const input = route.request().postDataJSON() as FlagRuleInput;
      const targetFlagName = ruleTargetName(input);
      const rule = { id: nextRuleId++, targetFlagName, ...input, targetTrash: input.targetTrash ?? false };
      rules.push(rule);
      await route.fulfill({ status: 201, json: rule });
      return;
    }

    const managedRule = url.pathname.match(/^\/api\/rules\/(\d+)$/);
    if (managedRule) {
      const id = Number(managedRule[1]);
      const index = rules.findIndex(rule => rule.id === id);
      if (index >= 0) {
        if (route.request().method() === "PUT") {
          const input = route.request().postDataJSON() as FlagRuleInput;
          const targetFlagName = ruleTargetName(input);
          rules[index] = { id, targetFlagName, ...input, targetTrash: input.targetTrash ?? false };
          await route.fulfill({ status: 204 });
          return;
        }
        if (route.request().method() === "DELETE") {
          rules.splice(index, 1);
          await route.fulfill({ status: 204 });
          return;
        }
      }
    }

    const execution = url.pathname.match(/^\/api\/rules\/(\d+)\/execute$/);
    if (execution && route.request().method() === "POST") {
      const rule = rules.find(candidate => candidate.id === Number(execution[1]));
      if (rule) {
        const destination = rule.targetTrash ? trash : rule.targetFlagName ? flags.get(rule.targetFlagName) : undefined;
        const matches = messages.filter(message => !trash.has(message.id) &&
          ((destination && !destination.has(message.id)) || (rule.markAsRead && !message.isRead)) &&
          rule.conditions.every(condition => condition.field === "subject" &&
            message.subject.toLowerCase().includes(condition.value.toLowerCase())));
        for (const message of matches) {
          destination?.add(message.id);
          if (rule.markAsRead) message.isRead = true;
        }
        await route.fulfill({ json: { appliedCount: matches.length } });
        return;
      }
    }

    if (url.pathname === "/api/flags" && route.request().method() === "POST") {
      const { name } = route.request().postDataJSON() as { name: string };
      flags.set(name, new Set());
      flagOrder.push(nextFlagId);
      flagIds.set(name, nextFlagId++);
      await route.fulfill({ status: 201 });
      return;
    }

    if (url.pathname === "/api/flags/order" && route.request().method() === "PUT") {
      flagOrder = (route.request().postDataJSON() as { ids: number[] }).ids;
      await route.fulfill({ status: 204 });
      return;
    }

    const dissolve = url.pathname.match(/^\/api\/flags\/(\d+)\/dissolve$/);
    if (dissolve && route.request().method() === "POST") {
      const sourceId = Number(dissolve[1]);
      const { targetId, trash: toTrash } = route.request().postDataJSON() as { targetId?: number; trash?: boolean };
      const source = [...flagIds].find(([, id]) => id === sourceId)?.[0];
      const target = [...flagIds].find(([, id]) => id === targetId)?.[0];
      if (source && (toTrash || target)) {
        const messages = flags.get(source)!;
        if (toTrash) {
          for (const id of messages) trash.add(id);
        } else if (target) {
          flags.set(target, new Set([...flags.get(target)!, ...messages]));
        }
        flags.delete(source);
        flagIds.delete(source);
        flagOrder = flagOrder.filter(id => id !== sourceId);
        await route.fulfill({ status: 204 });
        return;
      }
    }

    const managedFlag = url.pathname.match(/^\/api\/flags\/(\d+)$/);
    if (managedFlag) {
      const id = Number(managedFlag[1]);
      const previous = [...flagIds].find(([, candidate]) => candidate === id)?.[0];
      if (previous) {
        const assigned = flags.get(previous)!;
        flags.delete(previous);
        flagIds.delete(previous);
        if (route.request().method() === "PUT") {
          const { name } = route.request().postDataJSON() as { name: string };
          flags.set(name, assigned);
          flagIds.set(name, id);
        } else {
          flagOrder = flagOrder.filter(candidate => candidate !== id);
        }
        await route.fulfill({ status: 204 });
        return;
      }
    }

    if (url.pathname === "/api/messages") {
      const { searchParams } = url;
      const flag = searchParams.get("flag");
      const inTrash = searchParams.get("trash") === "true";
      const term = searchParams.get("search") ?? "";
      const sort = searchParams.get("sort");
      const direction = searchParams.get("direction") === "asc" ? 1 : -1;
      const matches = messages
        .filter(message => trash.has(message.id) === inTrash &&
          (inTrash || !flag || hasFlag(message.id, flag)) && message.subject.includes(term))
        .sort((left, right) => {
          if (sort === "sizeBytes") {
            if (left.sizeBytes === null) return right.sizeBytes === null ? 0 : 1;
            if (right.sizeBytes === null) return -1;
            return direction * (left.sizeBytes - right.sizeBytes);
          }
          const field = sort === "subject" || sort === "sender" ? sort : "receivedAt";
          return direction * (left[field] ?? "").localeCompare(right[field] ?? "");
        });
      await route.fulfill({ json: { messages: matches, total: matches.length, pageSize: 25 } });
      return;
    }

    const assignment = url.pathname.match(/^\/api\/messages\/(\d+)\/flags$/);
    if (assignment && route.request().method() === "PUT") {
      const { flag } = route.request().postDataJSON() as { flag: string };
      flags.get(flag)?.add(Number(assignment[1]));
      await route.fulfill({ status: 204 });
      return;
    }

    const read = url.pathname.match(/^\/api\/messages\/(\d+)\/read$/);
    if (read && ["PUT", "DELETE"].includes(route.request().method())) {
      const message = messages.find(item => item.id === Number(read[1]));
      if (message) {
        message.isRead = route.request().method() === "PUT";
        await route.fulfill({ status: 204 });
        return;
      }
    }

    const compose = url.pathname.match(/^\/api\/messages\/1\/compose\/(reply|forward)$/);
    if (compose && route.request().method() === "GET") {
      const reply = compose[1] === "reply";
      await route.fulfill({ json: {
        to: reply ? "antwort@example.test" : "",
        subject: reply ? "Re: Garten Plan" : "Fwd: Garten Plan",
        body: reply ? "\n\n> Beispiel" : "\n\nWeitergeleitete Nachricht\nBeispiel",
        attachments: reply ? [] : testAttachments,
        canSend: true
      } });
      return;
    }

    if (compose && route.request().method() === "POST") {
      await route.fulfill({ status: 204 });
      return;
    }

    const deleted = url.pathname.match(/^\/api\/messages\/(\d+)\/trash$/);
    if (deleted && route.request().method() === "PUT") {
      trash.add(Number(deleted[1]));
      await route.fulfill({ status: 204 });
      return;
    }

    const opened = url.pathname.match(/^\/api\/messages\/(\d+)$/);
    if (opened && route.request().method() === "GET") {
      const message = messages.find(item => item.id === Number(opened[1]));
      if (message) {
        await route.fulfill({
          json: {
            message,
            recipients: "Test",
            body: "Termin (https://example.test/termine). javascript:alert(1)",
            flags: [...flags].filter(([, ids]) => ids.has(message.id)).map(([flag]) => flag),
            isTrashed: trash.has(message.id),
            attachments: message.id === 1 ? testAttachments : [],
            attachmentsPending: false,
            fileTypeIconsAvailable: true
          }
        });
        return;
      }
    }

    if (url.pathname === "/api/file-type-icons/txt") {
      await route.fulfill({ contentType: "image/png", body: testFileIcon });
      return;
    }

    if (url.pathname === "/api/messages/1/attachments/1") {
      const disposition = url.searchParams.get("download") === "true" ? "attachment" : "inline";
      await route.fulfill({
        contentType: "text/plain",
        headers: { "content-disposition": `${disposition}; filename=Hinweise.txt` },
        body: "Anhangsvorschau"
      });
      return;
    }

    if (url.pathname === "/api/messages/1/attachments/2" || url.pathname === "/api/messages/1/attachments.zip") {
      const filename = url.pathname.endsWith("/2") ? "Archiv.zip" : "Anhaenge-1.zip";
      await route.fulfill({
        contentType: "application/zip",
        headers: { "content-disposition": `attachment; filename=${filename}` },
        body: "ZIP download fixture"
      });
      return;
    }
    await route.fulfill({ status: 404 });
  });
});

test("starts in the inbox and omits the all-messages entry", async ({ page }) => {
  const inboxRequest = page.waitForRequest(request => {
    const url = new URL(request.url());
    return url.pathname === "/api/messages" && url.searchParams.get("flag") === "Inbox";
  });
  await page.goto("/");
  await inboxRequest;
  await expect(folder(page, "Inbox")).toHaveAttribute("aria-pressed", "true");
  await expect(folder(page, "Alle Nachrichten")).toHaveCount(0);
  await folder(page, "Haus").click();
  await page.getByRole("link", { name: "MailStorage Startseite" }).click();
  await expect(folder(page, "Inbox")).toHaveAttribute("aria-pressed", "true");
});

test("wraps attachment stickers and opens or saves files from their context menus", async ({ page }) => {
  const fileRequests: string[] = [];
  page.context().on("request", request => {
    if (/\/api\/messages\/\d+\/attachments(?:\/|\.zip)/.test(request.url())) {
      fileRequests.push(request.url());
    }
  });
  await page.goto("/");
  await page.getByRole("button", { name: /Garten Plan/ }).click();
  const attachments = page.getByRole("region", { name: "Anhänge" });
  await expect(attachments.locator(".attachment-name")).toHaveText(testAttachments.map(file => file.name));
  await expect(attachments.getByRole("link")).toHaveText(["Alle als ZIP speichern"]);
  const stickers = attachments.locator(".attachment-sticker");
  const countRows = () => stickers.evaluateAll(elements =>
    new Set(elements.map(element => Math.round(element.getBoundingClientRect().top))).size);
  expect(await countRows()).toBeLessThanOrEqual(3);
  await page.setViewportSize({ width: 390, height: 840 });
  const narrowRows = await countRows();
  expect(narrowRows).toBeGreaterThan(1);
  expect(narrowRows).toBeLessThan(testAttachments.length);
  await page.setViewportSize({ width: 1280, height: 850 });

  const text = attachments.getByRole("button", { name: "Hinweise.txt", exact: true });
  const zip = attachments.getByRole("button", { name: "Archiv.zip", exact: true });
  await expect(text.locator(".attachment-icon")).toHaveAttribute("data-type", "text");
  const systemIcon = text.locator(".attachment-system-icon");
  await expect(systemIcon).toBeVisible();
  await expect(systemIcon).toHaveJSProperty("naturalWidth", 16);
  await expect(systemIcon).toHaveJSProperty("naturalHeight", 16);
  await expect(systemIcon).toHaveCSS("width", "16px");
  await expect(systemIcon).toHaveCSS("height", "16px");
  await expect(text.locator(".attachment-icon-fallback")).toBeHidden();
  await expect(zip.locator(".attachment-icon")).toHaveAttribute("data-type", "archive");
  await expect(zip.locator(".attachment-icon-fallback")).toBeVisible();
  await expect(zip.locator(".attachment-icon-fallback")).toHaveCSS("width", "16px");
  await expect(zip.locator(".attachment-icon-fallback")).toHaveCSS("height", "16px");
  await expect(attachments.getByRole("button", { name: "Rechnung.pdf" }).locator(".attachment-icon"))
    .toHaveText("PDF");

  await text.click();
  const textMenu = attachments.getByRole("menu", { name: "Aktionen für Hinweise.txt" });
  await expect(textMenu.getByRole("menuitem", { name: "Öffnen" })).toBeFocused();
  await page.keyboard.press("Escape");
  await expect(textMenu).toHaveCount(0);
  await expect(text).toBeFocused();
  expect(fileRequests).toHaveLength(0);

  await text.click({ button: "right" });
  const previewEvent = page.waitForEvent("popup");
  await textMenu.getByRole("menuitem", { name: "Öffnen" }).click();
  const preview = await previewEvent;
  await expect(preview.getByText("Anhangsvorschau")).toBeVisible();
  await preview.close();

  await zip.press("Shift+F10");
  const zipMenu = attachments.getByRole("menu", { name: "Aktionen für Archiv.zip" });
  await expect(zipMenu.getByRole("menuitem", { name: "Öffnen" })).toBeFocused();
  await page.keyboard.press("ArrowDown");
  await expect(zipMenu.getByRole("menuitem", { name: "Speichern" })).toBeFocused();
  const singleEvent = page.waitForEvent("download");
  await page.keyboard.press("Enter");
  expect((await singleEvent).suggestedFilename()).toBe("Archiv.zip");

  const allEvent = page.waitForEvent("download");
  await attachments.getByRole("link", { name: "Alle als ZIP speichern" }).click();
  expect((await allEvent).suggestedFilename()).toBe("Anhaenge-1.zip");
});

test("combines a flag with text search, preserves sorting on reload, and assigns flags by dragging", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  await page.getByRole("button", { name: "Betreff" }).click();
  await expect(page.getByRole("row").nth(1)).toContainText("Garten Plan");
  await expect(page.getByRole("row").nth(1)).toContainText("2,4 kB");
  await page.getByRole("searchbox", { name: "Archiv durchsuchen" }).fill("Garten");
  await expect(page.getByRole("row")).toHaveCount(2);
  await expect(page.getByRole("row").nth(1)).toContainText("Garten Plan");
  await page.reload();
  await expect(page.getByRole("searchbox")).toHaveValue("Garten");
  await expect(folder(page, "Haus")).toHaveAttribute("aria-pressed", "true");
  await expect(page.getByRole("main").getByRole("heading", { name: "Haus", exact: true })).toHaveCount(0);
  await expect(page.locator(".list-toolbar")).not.toContainText(/\d+ Nachrichten/);
  await expect(page.getByRole("columnheader", { name: "Betreff" })).toHaveAttribute("aria-sort", "ascending");

  await page.getByRole("row", { name: /Garten Plan/ }).dragTo(folder(page, "Ebay"));
  await expect(page.getByRole("status")).toContainText("Flag „Ebay“ gesetzt.");
  await folder(page, "Ebay").click();
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /Garten Markt/ })).toBeVisible();
});

test("opening a message marks it read and makes only web or mail links clickable", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  const subject = page.getByRole("button", { name: /Garten Plan/ });
  const hausCount = folder(page, "Haus").locator(".flag-count");
  const inboxCount = folder(page, "Inbox").locator(".flag-count");
  await expect(hausCount).toHaveText("1 / 2");
  await expect(inboxCount).toHaveText("2 / 3");
  const baselines = await folder(page, "Haus").locator(".flag-label").evaluate(label => {
    return Array.from(label.children, element => {
      const marker = document.createElement("span");
      marker.style.cssText = "display:inline-block;width:0;height:0";
      element.append(marker);
      const position = marker.getBoundingClientRect().top;
      marker.remove();
      return position;
    });
  });
  expect(baselines[0]).toBe(baselines[1]);
  await expect(folder(page, "Papierkorb").locator(".flag-count")).toHaveText("0 / 0");
  await expect(subject).toHaveCSS("font-weight", "650");
  await expect(page.getByRole("button", { name: "Regal" })).toHaveCSS("font-weight", "400");

  const saved = page.waitForResponse(response => response.url().endsWith("/messages/1/read") && response.ok());
  await subject.click();
  const size = page.locator(".message-meta dt").filter({ hasText: /^Größe$/ }).locator("+ dd");
  await expect(size).toHaveText("2,4 kB");
  await expect(size).toHaveAttribute("title", "2400 B");
  const bodyLink = page.getByRole("link", { name: "https://example.test/termine" });
  await expect(bodyLink).toHaveAttribute("href", "https://example.test/termine");
  await expect(bodyLink).toHaveAttribute("target", "_blank");
  await expect(page.locator(".message-body")).toContainText("javascript:alert(1)");
  await expect(page.locator(".message-body a")).toHaveCount(1);
  await saved;
  await expect(hausCount).toHaveText("0 / 2");
  await expect(inboxCount).toHaveText("1 / 3");
  await page.getByRole("button", { name: /Zur Nachrichtenliste/ }).click();
  await expect(subject).toHaveCSS("font-weight", "400");
  await page.reload();
  await expect(subject).toHaveCSS("font-weight", "400");
  await expect(hausCount).toHaveText("0 / 2");
});

test("uses a message row menu to change read status and compose reply and forward inside MailStorage", async ({ page }) => {
  await page.emulateMedia({ colorScheme: "dark" });
  await page.goto("/");
  const row = page.getByRole("row", { name: /Garten Plan/ });
  const subject = row.getByRole("button");
  const menu = page.getByRole("menu", { name: "Nachrichtenaktionen" });
  const count = folder(page, "Inbox").locator(".flag-count");

  await row.getByText("Ada", { exact: true }).click({ button: "right" });
  await expect(menu).toHaveCSS("background-color", "rgb(255, 255, 255)");
  await expect(menu.getByRole("menuitem", { name: "Antworten" })).toHaveCSS("color", "rgb(23, 38, 32)");
  await menu.getByRole("menuitem", { name: "Als gelesen markieren", exact: true }).click();
  await expect(subject).toHaveCSS("font-weight", "400");
  await expect(count).toHaveText("1 / 3");
  await subject.press("Shift+F10");
  await menu.getByRole("menuitem", { name: "Als ungelesen markieren", exact: true }).click();
  await expect(subject).toHaveCSS("font-weight", "650");
  await expect(count).toHaveText("2 / 3");
  await page.reload();
  await expect(subject).toHaveCSS("font-weight", "650");

  await subject.press("Shift+F10");
  await menu.getByRole("menuitem", { name: "Antworten" }).click();
  await expect(page.getByRole("heading", { name: "Antworten" })).toBeVisible();
  await expect(page.getByLabel("An", { exact: true })).toHaveValue("antwort@example.test");
  await expect(page.getByLabel("Betreff")).toHaveValue("Re: Garten Plan");
  await expect(page.getByLabel("Nachricht", { exact: true })).toHaveValue("\n\n> Beispiel");
  await page.getByRole("button", { name: /Zur Nachrichtenliste/ }).click();
  await expect(subject).toHaveCSS("font-weight", "650");

  await subject.press("Shift+F10");
  await menu.getByRole("menuitem", { name: "Weiterleiten" }).click();
  await expect(page.getByLabel("An", { exact: true })).toHaveValue("");
  await expect(page.getByLabel("Betreff")).toHaveValue("Fwd: Garten Plan");
  await expect(page.getByText(/Anhänge:.*Archiv.zip/)).toBeVisible();
  await page.getByLabel("An", { exact: true }).fill("ziel@example.test");
  await page.getByLabel("Nachricht", { exact: true }).fill("Meine Weiterleitung");
  const sent = page.waitForRequest(request => request.method() === "POST" && request.url().endsWith("/compose/forward"));
  await page.getByRole("button", { name: "Senden", exact: true }).click();
  expect((await sent).postDataJSON()).toEqual({
    to: "ziel@example.test", subject: "Fwd: Garten Plan", body: "Meine Weiterleitung"
  });
  await expect(page.getByRole("status")).toHaveText("Mail gesendet.");
  await expect(subject).toBeVisible();
});

test("moves a message from its flag into the trash and keeps the original available", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  await page.getByRole("button", { name: /Garten Plan/ }).click();
  await page.getByRole("button", { name: "Löschen", exact: true }).click();
  await expect(page.getByRole("status")).toContainText("Nachricht in den Papierkorb verschoben.");
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toHaveCount(0);
  await expect(page.getByRole("row", { name: /Regal/ })).toBeVisible();
  await folder(page, "Inbox").click();
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toHaveCount(0);
  await page.getByRole("button", { name: /^Papierkorb/ }).click();
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
  await page.reload();
  await expect(page.getByRole("button", { name: /^Papierkorb/ })).toHaveAttribute("aria-pressed", "true");
  await page.getByRole("button", { name: /Garten Plan/ }).click();
  await expect(page.getByRole("link", { name: "Original als .eml laden" })).toBeVisible();
  await expect(page.getByRole("button", { name: "Löschen", exact: true })).toHaveCount(0);
});

test("moves a dragged message to the paper bin without opening it", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  const message = page.getByRole("row", { name: /Garten Plan/ });
  const trash = folder(page, "Papierkorb");
  const table = page.getByRole("table", { name: "Nachrichten" });
  await expect(table).toBeVisible();
  const tableTop = await table.evaluate(element => element.getBoundingClientRect().top);
  await message.dragTo(trash);

  const notice = page.getByRole("status");
  await expect(notice).toHaveText("Nachricht in den Papierkorb verschoben.");
  await expect(notice).toHaveCSS("position", "fixed");
  await expect(notice).toHaveCSS("bottom", "16px");
  await expect(notice).toHaveCSS("right", "16px");
  expect(await table.evaluate(element => element.getBoundingClientRect().top)).toBe(tableTop);
  await expect(message).toHaveCount(0);
  await expect(folder(page, "Haus").locator(".flag-count")).toHaveText("0 / 1");
  await expect(trash.locator(".flag-count")).toHaveText("1 / 1");
  await expect(trash).not.toHaveClass(/drop-target/);
  await expect(notice).toBeHidden({ timeout: 6500 });
  await trash.click();
  await expect(message).toBeVisible();
  await expect(message.getByRole("button")).toHaveAttribute("data-unread", "");
});

test("uses a unified dark header and compact list padding", async ({ page }) => {
  await page.emulateMedia({ colorScheme: "dark" });
  await page.goto("/");
  await expect(page.getByRole("banner")).toHaveCSS("background-color", "rgb(23, 41, 35)");
  await expect(page.getByRole("link", { name: "MailStorage Startseite" })).toHaveCSS(
    "background-color", "rgba(0, 0, 0, 0)"
  );
  await expect(page.getByRole("main")).toHaveCSS("padding-left", "4px");
  await expect(page.getByRole("navigation", { name: "Flags" }).getByRole("heading")).toHaveCount(0);
  await page.emulateMedia({ colorScheme: "light" });
  await expect(page.getByRole("banner")).toHaveCSS("background-color", "rgb(255, 255, 255)");
});

test("fits 25 rows on a desktop screen and keeps column headings visible on a short screen", async ({ page }) => {
  const messages: ArchiveMessage[] = Array.from({ length: 58 }, (_, index) => ({
    id: index + 1,
    subject: `Nachricht ${index + 1} – ${"Ein langer Betreff ".repeat(20)}`,
    sender: `Absender ${index + 1}`,
    receivedAt: "2025-03-01T10:00:00Z",
    isRead: false,
    sizeBytes: 1200
  }));
  await page.route(url => url.pathname === "/api/messages", async route => {
    const offset = Number(new URL(route.request().url()).searchParams.get("offset") ?? 0);
    await route.fulfill({ json: { messages: messages.slice(offset, offset + 25), total: messages.length, pageSize: 25 } });
  });

  await page.setViewportSize({ width: 1917, height: 1014 });
  await page.goto("/");
  const rows = page.locator("tbody tr");
  const scroller = page.locator("mail-message-list");
  await expect(rows).toHaveCount(25);
  await expect(rows.last()).toBeInViewport({ ratio: 1 });
  await expect(page.getByRole("button", { name: "Weiter" })).toBeInViewport({ ratio: 1 });
  const overflows = await scroller.evaluate(element => ({
    list: element.scrollHeight - element.clientHeight,
    document: document.documentElement.scrollHeight - window.innerHeight
  }));
  expect(overflows).toEqual({ list: 0, document: 0 });
  const sidebarBackground = await page.locator(".sidebar").evaluate(element => getComputedStyle(element).backgroundColor);
  await expect(page.getByRole("main")).toHaveCSS("background-color", sidebarBackground);
  await expect(page.getByRole("table", { name: "Nachrichten" })).toHaveCSS("background-color", sidebarBackground);

  await page.getByRole("button", { name: "Weiter" }).click();
  await expect(rows.first()).toContainText("Nachricht 26");
  await expect(rows).toHaveCount(25);

  await page.setViewportSize({ width: 1280, height: 540 });
  const header = page.getByRole("columnheader", { name: "Betreff" });
  await scroller.evaluate(element => { element.scrollTop = element.scrollHeight; });
  expect(await scroller.evaluate(element => element.scrollTop)).toBeGreaterThan(0);
  await expect(header).toBeInViewport({ ratio: 1 });
  await expect(page.getByRole("banner")).toBeInViewport({ ratio: 1 });
});

test("creates, renames and removes flags while keeping their messages in the archive", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Flags verwalten" }).click();
  await expect(page.getByRole("button", { name: /Zur Nachrichtenliste/ })).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Flags verwalten" })).toHaveCount(0);
  const labelBeforeField = await page.locator('label[for="new-flag"]').evaluate(label => {
    const labelBounds = label.getBoundingClientRect();
    const fieldBounds = document.getElementById("new-flag")!.getBoundingClientRect();
    return labelBounds.right <= fieldBounds.left &&
      labelBounds.top < fieldBounds.bottom && labelBounds.bottom > fieldBounds.top;
  });
  expect(labelBeforeField).toBe(true);
  await page.getByRole("textbox", { name: "Neues Flag" }).fill("Reisen");
  await page.getByRole("button", { name: "Anlegen" }).click();
  await expect(folder(page, "Reisen")).toBeVisible();

  await expect(page.getByRole("menu")).toHaveCount(0);
  const flagRow = page.locator(".managed-flag-row").filter({ hasText: "Haus" });
  await expect(flagRow).toHaveCSS("align-items", "baseline");
  await flagRow.click({ button: "right" });
  await page.getByRole("menuitem", { name: "Umbenennen" }).click();
  await page.getByRole("textbox", { name: "Name für Haus" }).fill("Zuhause");
  await page.getByRole("button", { name: "Speichern" }).click();
  await folder(page, "Zuhause").click();
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();

  await page.getByRole("button", { name: "Flags verwalten" }).click();
  await page.locator(".managed-flag-row").filter({ hasText: "Zuhause" }).click({ button: "right" });
  await page.getByRole("menuitem", { name: "Entfernen" }).click();
  await page.getByRole("button", { name: "Flag entfernen", exact: true }).click();
  await expect(folder(page, "Zuhause")).toHaveCount(0);
  await expect(page).toHaveURL(/[?&]flag=Inbox(?:&|$)/);
  await folder(page, "Inbox").click();
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
});

test("creates, toggles, edits and removes flag rules", async ({ page }) => {
  await page.goto("/");
  const flagManagement = page.getByRole("button", { name: "Flags verwalten" });
  await expect(flagManagement.locator("+ button")).toHaveText("Regeln verwalten");
  await page.getByRole("button", { name: "Regeln verwalten" }).click();
  await expect(page.getByText("Noch keine Regeln angelegt.")).toBeVisible();
  await expect(page.getByRole("button", { name: /Zur Nachrichtenliste/ })).toHaveCount(0);

  await page.getByRole("textbox", { name: "Regelname" }).fill("Chef-Mails");
  await page.getByLabel("Ziel-Flag").selectOption({ label: "Haus" });
  await page.getByLabel("Konto").selectOption({ label: "Privat" });
  await page.getByLabel("Wert für Bedingung 1").fill("chef@example.com");
  await page.getByRole("button", { name: "Regel speichern" }).click();

  const rule = page.locator(".managed-rule");
  await expect(rule).toContainText("Chef-Mails");
  await expect(rule).toContainText("Ziel: Haus");
  await expect(rule).toContainText("Privat");
  await expect(rule).toContainText("Absender Adresse oder Domain: chef@example.com");
  await expect(page.getByRole("textbox", { name: "Regelname" })).toHaveValue("");
  await expect(rule.getByRole("checkbox")).toHaveCount(0);
  await expect(rule.getByRole("button")).toHaveCount(0);

  const menu = page.getByRole("menu", { name: "Aktionen für Chef-Mails" });
  await rule.click({ button: "right" });
  await menu.getByRole("menuitem", { name: "Deaktivieren", exact: true }).click();
  await expect(rule).toContainText("Deaktiviert");
  await rule.press("Shift+F10");
  const activate = menu.getByRole("menuitem", { name: "Aktivieren", exact: true });
  await expect(activate).toBeFocused();
  await activate.click();
  await expect(rule.locator(".managed-rule-meta").first()).toHaveText("Aktiv");

  await rule.press("Shift+F10");
  await menu.getByRole("menuitem", { name: "Bearbeiten" }).click();
  await page.getByLabel("Wert für Bedingung 1").fill("team@example.com");
  await page.getByRole("button", { name: "Regel aktualisieren" }).click();
  await expect(rule).toContainText("team@example.com");
  await rule.click({ button: "right" });
  await menu.getByRole("menuitem", { name: "Löschen" }).click();
  await expect(page.locator(".managed-rule")).toHaveCount(0);
  await page.setViewportSize({ width: 390, height: 840 });
  await page.getByRole("button", { name: "Flags", exact: true }).click();
  await folder(page, "Inbox").click();
  await expect(page.getByRole("table", { name: "Nachrichten" })).toBeVisible();
});

test("runs a trash rule from its context menu and refreshes the mailbox counts", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Regeln verwalten" }).click();
  await page.getByRole("textbox", { name: "Regelname" }).fill("Markt in den Papierkorb");
  await page.getByLabel("Ziel-Flag").selectOption({ label: "Papierkorb" });
  await page.getByLabel("Feld für Bedingung 1").selectOption("subject");
  await page.getByLabel("Wert für Bedingung 1").fill("Markt");
  await page.getByRole("button", { name: "Regel speichern" }).click();

  const rule = page.locator(".managed-rule");
  await expect(rule).toContainText("Ziel: Papierkorb");
  await rule.click({ button: "right" });
  await page.getByRole("menuitem", { name: "Ausführen", exact: true }).click();
  await expect(page.getByRole("status")).toHaveText("Regel ausgeführt. 1 Mail geändert.");
  await expect(folder(page, "Papierkorb").locator(".flag-count")).toHaveText("1 / 1");
  await expect(folder(page, "Ebay").locator(".flag-count")).toHaveText("0 / 0");

  await rule.press("Shift+F10");
  await page.getByRole("menuitem", { name: "Ausführen", exact: true }).click();
  await expect(page.getByRole("status")).toHaveText("Regel ausgeführt. Keine Mail geändert.");
  await folder(page, "Papierkorb").click();
  await expect(page.getByRole("row", { name: /Garten Markt/ })).toBeVisible();
});

test("saves, edits and runs a rule that marks mail as read without a target flag", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Regeln verwalten" }).click();
  await page.getByRole("textbox", { name: "Regelname" }).fill("Markt als gelesen");
  await page.getByLabel("Feld für Bedingung 1").selectOption("subject");
  await page.getByLabel("Wert für Bedingung 1").fill("Markt");
  const markAsRead = page.getByRole("checkbox", { name: "Als gelesen markieren" });
  await markAsRead.check();
  await page.getByRole("button", { name: "Regel speichern" }).click();

  const rule = page.locator(".managed-rule");
  await expect(rule).toContainText("Als gelesen markieren");
  await rule.click({ button: "right" });
  await page.getByRole("menuitem", { name: "Bearbeiten", exact: true }).click();
  await expect(markAsRead).toBeChecked();
  await expect(page.getByLabel("Ziel-Flag")).toHaveValue("");
  await page.getByRole("button", { name: "Abbrechen" }).click();

  await rule.click({ button: "right" });
  await page.getByRole("menuitem", { name: "Ausführen", exact: true }).click();
  await expect(page.getByRole("status")).toHaveText("Regel ausgeführt. 1 Mail geändert.");
  await expect(folder(page, "Ebay").locator(".flag-count")).toHaveText("0 / 1");
  await folder(page, "Ebay").click();
  await expect(page.getByRole("button", { name: "Garten Markt" })).not.toHaveAttribute("data-unread");
});

test("persists the sidebar order and keeps counts beside the flag names", async ({ page }) => {
  await page.goto("/");
  const names = page.locator(".flag-row .flag-name");
  await expect(names).toHaveText(["Inbox", "Haus", "Ebay"]);
  const countGap = await folder(page, "Haus").evaluate(button => {
    const name = button.querySelector(".flag-name")!.getBoundingClientRect();
    const count = button.querySelector(".flag-count")!.getBoundingClientRect();
    return count.left - name.right;
  });
  expect(countGap).toBeLessThan(14);

  const ebayGrip = page.getByRole("button", { name: "Ebay verschieben" });
  await ebayGrip.dragTo(folder(page, "Haus"), { targetPosition: { x: 16, y: 3 } });
  await expect(names).toHaveText(["Inbox", "Ebay", "Haus"]);
  await page.reload();
  await expect(names).toHaveText(["Inbox", "Ebay", "Haus"]);
  await ebayGrip.press("ArrowDown");
  await expect(names).toHaveText(["Inbox", "Haus", "Ebay"]);
});

test("wraps flag names at word boundaries and closes the gap to the message list", async ({ page }) => {
  const name = "IT Berichterstattungsverantwortliche";
  await page.setViewportSize({ width: 1280, height: 850 });
  await page.goto("/");
  await page.getByRole("button", { name: "Flags verwalten" }).click();
  await page.getByRole("textbox", { name: "Neues Flag" }).fill(name);
  await page.getByRole("button", { name: "Anlegen" }).click();
  const longFlag = folder(page, name);
  await expect(longFlag).toBeVisible();
  await folder(page, "Inbox").click();
  await expect(page.getByRole("table", { name: "Nachrichten" })).toBeVisible();

  const linesForLongWord = await longFlag.locator(".flag-name").evaluate(element => {
    const text = Array.from(element.childNodes).find(node => node.nodeType === Node.TEXT_NODE)!;
    const longWord = document.createRange();
    longWord.setStart(text, "IT ".length);
    longWord.setEnd(text, text.textContent!.length);
    return new Set(Array.from(longWord.getClientRects(), rect => rect.top)).size;
  });
  expect(linesForLongWord).toBe(1);
  await expect(longFlag).toHaveAttribute("title", name);
  await expect(longFlag.locator(".flag-count")).toHaveCSS("color", "rgb(173, 184, 179)");

  const gap = await page.getByRole("button", { name: "Inbox verschieben" }).evaluate(grip => {
    const list = document.querySelector(".list-card")!.getBoundingClientRect();
    return list.left - grip.getBoundingClientRect().right;
  });
  expect(gap).toBe(8);
});

test("dissolves a flag into another flag through the context menu", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  await page.getByRole("button", { name: "Flags verwalten" }).click();
  const source = page.locator(".managed-flag-row").filter({ hasText: "Haus" });
  await source.press("Shift+F10");
  await page.getByRole("menuitem", { name: "Auflösen" }).click();
  const target = page.getByRole("combobox", { name: "Ziel" });
  await expect(target.locator("option:not([hidden])")).toHaveText(["Inbox", "Ebay", "Papierkorb"]);
  await expect(target.locator("hr + option")).toHaveText("Papierkorb");
  await expect(target).toHaveValue("");
  await expect(target).toHaveJSProperty("required", true);
  await target.selectOption({ label: "Ebay" });
  await page.getByRole("button", { name: "Flag auflösen", exact: true }).click();
  await expect(folder(page, "Haus")).toHaveCount(0);
  await expect(page).toHaveURL(/[?&]flag=Ebay(?:&|$)/);
  await folder(page, "Ebay").click();
  await expect(folder(page, "Ebay")).toHaveAttribute("aria-pressed", "true");
  await expect(page.locator("tbody tr")).toHaveCount(3);
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /Garten Markt/ })).toBeVisible();
});

test("offers the trash as a destination for the last user flag", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  await page.getByRole("button", { name: "Flags verwalten" }).click();
  await page.locator(".managed-flag-row").filter({ hasText: "Ebay" }).click({ button: "right" });
  await page.getByRole("menuitem", { name: "Entfernen" }).click();
  await page.getByRole("button", { name: "Flag entfernen", exact: true }).click();
  await expect(folder(page, "Ebay")).toHaveCount(0);

  await page.locator(".managed-flag-row").filter({ hasText: "Haus" }).click({ button: "right" });
  const dissolve = page.getByRole("menuitem", { name: "Auflösen" });
  await expect(dissolve).toBeEnabled();
  await dissolve.click();
  await page.getByRole("combobox", { name: "Ziel" }).selectOption({ label: "Papierkorb" });
  await page.getByRole("button", { name: "Flag auflösen", exact: true }).click();

  await expect(folder(page, "Haus")).toHaveCount(0);
  await expect(page).toHaveURL(/[?&]trash=true(?:&|$)/);
  await folder(page, "Papierkorb").click();
  await expect(folder(page, "Papierkorb")).toHaveAttribute("aria-pressed", "true");
  await expect(page.locator("tbody tr")).toHaveCount(2);
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /Regal/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /Garten Markt/ })).toHaveCount(0);
});

test("sorts the message list by size in both directions and keeps the order on reload", async ({ page }) => {
  await page.goto("/");
  const sortBySize = page.getByRole("button", { name: "Größe", exact: true });
  const sizes = page.locator("tbody tr td.message-size");
  const header = page.getByRole("columnheader", { name: "Größe", exact: true });

  await sortBySize.click();
  await expect(header).toHaveAttribute("aria-sort", "ascending");
  await expect(sizes).toHaveText(["800 B", "2,4 kB", "–"]);

  await sortBySize.click();
  await expect(header).toHaveAttribute("aria-sort", "descending");
  await expect(sizes).toHaveText(["2,4 kB", "800 B", "–"]);

  await page.reload();
  await expect(header).toHaveAttribute("aria-sort", "descending");
  await expect(sizes).toHaveText(["2,4 kB", "800 B", "–"]);
});
