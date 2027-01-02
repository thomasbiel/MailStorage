import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import type { ArchiveAccount, ArchiveAccountInput, ArchiveMessage, MailRule, MailRuleInput } from "../src/archive-api";

function folder(page: Page, name: string) {
  return page.locator(".folder-button").filter({ has: page.getByText(name, { exact: true }) });
}

const testAttachments = [
  "Hinweise.txt",
  "Archiv.zip",
  "Rechnung.pdf",
  "Foto.jpg",
  "Plan.xlsx",
  "Entwurf.docx",
  "Vortrag.pptx",
  "Nachricht.eml",
  "Audio.mp3",
  "Auswertung-mit-einem-laengeren-Dateinamen.csv"
].map((name, index) => ({ id: index + 1, name }));
const testFileIcon = Buffer.from(
  "iVBORw0KGgoAAAANSUhEUgAAABAAAAAQCAYAAAAf8/9hAAAAAXNSR0IArs4c6QAAAARnQU1BAACxjwv8YQUAAAAJcEhZcwAADsMAAA7DAcdvqGQAAAAWSURBVDhPY2Bg+P+fYRSMglEwChgYABVvAf8QZLR7AAAAAElFTkSuQmCC",
  "base64"
);
const ruleSource = {
  subject: "Garten Plan",
  senderAddresses: ["ada@example.test"],
  recipientAddresses: ["garten@example.test", "team@example.test"],
  body: "Hallo,\nbeim Termin geht es um\nden Garten.\nViele Grüße"
};

test.beforeEach(async ({ page }) => {
  const messages: ArchiveMessage[] = [
    {
      id: 1,
      subject: "Garten Plan",
      sender: "Ada",
      receivedAt: "2025-03-01T10:00:00Z",
      isRead: false,
      sizeBytes: 2400,
      hasAttachments: true
    },
    {
      id: 2,
      subject: "Regal",
      sender: "Emil",
      receivedAt: "2025-03-03T10:00:00Z",
      isRead: true,
      sizeBytes: 800,
      hasAttachments: false
    },
    {
      id: 3,
      subject: "Garten Markt",
      sender: "Kim",
      receivedAt: "2025-03-02T10:00:00Z",
      isRead: false,
      sizeBytes: null,
      hasAttachments: false
    },
    {
      id: 4,
      subject: "Neue Mail",
      sender: "Test",
      receivedAt: null,
      isRead: false,
      sizeBytes: 1_500_000,
      hasAttachments: false
    },
    {
      id: 5,
      subject: "Gesendete Mail",
      sender: "empfaenger@example.test",
      receivedAt: "2025-03-04T10:00:00Z",
      isRead: true,
      sizeBytes: 1200,
      hasAttachments: false
    }
  ];
  const messageFolders = new Map([
    [1, "Haus"],
    [2, "Haus"],
    [3, "Ebay"],
    [4, "Inbox"],
    [5, "Gesendet"]
  ]);
  const folderIds = new Map([
    ["Haus", 1],
    ["Ebay", 2],
    ["Inbox", 3],
    ["Papierkorb", 4],
    ["Gesendet", 5]
  ]);
  const trashFolder = "Papierkorb";
  const systemFolders = new Map([
    ["inbox", "Inbox"],
    ["trash", trashFolder],
    ["sent", "Gesendet"]
  ]);
  const folderType = (name: string | undefined) =>
    [...systemFolders].find(([, label]) => label === name)?.[0] ?? "custom";
  let folderOrder = [3, 1, 2, 5];
  let nextFolderId = 6;
  const folderRetention = new Map<number, number>([[4, 90]]);
  const rules: MailRule[] = [];
  let nextRuleId = 1;
  const accounts: ArchiveAccount[] = [
    {
      id: 1,
      displayName: "Privat",
      accountType: "pop3",
      lastFetchAt: "2027-01-01T10:58:28.0684577+00:00",
      lastFetchStatus: "No such host is known.",
      pop3Host: "pop3.web.de",
      pop3Port: 995,
      pop3SocketOptions: "SslOnConnect",
      pop3UserName: "privat@example.test",
      pop3PollIntervalMinutes: 15,
      pop3RetentionMonths: 3,
      smtpHost: "smtp.web.de",
      smtpPort: 587,
      smtpSocketOptions: "StartTls"
    },
    {
      id: 2,
      displayName: "Thunderbird",
      accountType: "archive",
      lastFetchAt: null,
      lastFetchStatus: null,
      pop3Host: null,
      pop3Port: null,
      pop3SocketOptions: null,
      pop3UserName: null,
      pop3PollIntervalMinutes: null,
      pop3RetentionMonths: null,
      smtpHost: null,
      smtpPort: null,
      smtpSocketOptions: null
    }
  ];
  let nextAccountId = 3;
  const folderName = (id: number) => [...folderIds].find(([, candidate]) => candidate === id)?.[0];
  const moveFolderMembers = (source: string, target: string) => {
    for (const [id, folder] of messageFolders) {
      if (folder === source) messageFolders.set(id, target);
    }
  };
  const folderCounts = (members: ArchiveMessage[]) => ({
    count: members.length,
    unreadCount: members.filter((message) => !message.isRead).length
  });
  const ruleTargetName = (input: MailRuleInput) =>
    input.targetFolderId === null ? null : (folderName(input.targetFolderId) ?? null);

  await page.context().route("**/api/**", async (route) => {
    const url = new URL(route.request().url());
    if (url.pathname === "/api/folders" && route.request().method() === "GET") {
      await route.fulfill({
        json: [...folderOrder, folderIds.get(trashFolder)!].map((id) => {
          const name = folderName(id);
          return {
            id,
            name,
            type: folderType(name),
            retentionDays: folderRetention.get(id) ?? null,
            ...folderCounts(messages.filter((message) => messageFolders.get(message.id) === name))
          };
        })
      });
      return;
    }

    if (url.pathname === "/api/accounts" && route.request().method() === "GET") {
      await route.fulfill({ json: accounts });
      return;
    }

    if (url.pathname === "/api/accounts" && route.request().method() === "POST") {
      const input = route.request().postDataJSON() as ArchiveAccountInput;
      const account: ArchiveAccount = {
        id: nextAccountId++,
        lastFetchAt: null,
        lastFetchStatus: null,
        ...input,
        pop3RetentionMonths: input.pop3RetentionMonths || null
      };
      accounts.push(account);
      await route.fulfill({ status: 201, json: account });
      return;
    }

    const accountTest = url.pathname.match(/^\/api\/accounts\/(\d+)\/test$/);
    if (accountTest && route.request().method() === "POST") {
      const id = Number(accountTest[1]);
      const account = accounts.find((candidate) => candidate.id === id);
      if (account) {
        if (account.accountType === "pop3") account.lastFetchStatus = null;
        await route.fulfill({
          json: {
            pop3: { status: "ok", message: null },
            smtp: { status: "failed", message: "SMTP-Anmeldung fehlgeschlagen" }
          }
        });
        return;
      }
    }

    const managedAccount = url.pathname.match(/^\/api\/accounts\/(\d+)$/);
    if (managedAccount) {
      const id = Number(managedAccount[1]);
      const index = accounts.findIndex((account) => account.id === id);
      if (index >= 0) {
        if (route.request().method() === "PUT") {
          const input = route.request().postDataJSON() as ArchiveAccountInput;
          accounts[index] = {
            ...accounts[index],
            ...input,
            pop3RetentionMonths: input.pop3RetentionMonths || null
          };
          await route.fulfill({ status: 204 });
          return;
        }
        if (route.request().method() === "DELETE") {
          accounts.splice(index, 1);
          await route.fulfill({ status: 204 });
          return;
        }
      }
    }

    if (url.pathname === "/api/rules" && route.request().method() === "GET") {
      await route.fulfill({ json: rules });
      return;
    }

    if (url.pathname === "/api/messages/1/rule-source" && route.request().method() === "GET") {
      await route.fulfill({ json: ruleSource });
      return;
    }

    if (url.pathname === "/api/rules" && route.request().method() === "POST") {
      const input = route.request().postDataJSON() as MailRuleInput;
      const targetFolderName = ruleTargetName(input);
      const rule = { id: nextRuleId++, targetFolderName, ...input };
      rules.push(rule);
      await route.fulfill({ status: 201, json: rule });
      return;
    }

    const managedRule = url.pathname.match(/^\/api\/rules\/(\d+)$/);
    if (managedRule) {
      const id = Number(managedRule[1]);
      const index = rules.findIndex((rule) => rule.id === id);
      if (index >= 0) {
        if (route.request().method() === "PUT") {
          const input = route.request().postDataJSON() as MailRuleInput;
          const targetFolderName = ruleTargetName(input);
          rules[index] = { id, targetFolderName, ...input };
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
      const rule = rules.find((candidate) => candidate.id === Number(execution[1]));
      if (rule) {
        const destination = rule.targetFolderName;
        const matches = messages.filter(
          (message) =>
            messageFolders.get(message.id) !== trashFolder &&
            ((destination && messageFolders.get(message.id) !== destination) || (rule.markAsRead && !message.isRead)) &&
            rule.conditions.every(
              (condition) =>
                condition.field === "subject" && message.subject.toLowerCase().includes(condition.value.toLowerCase())
            )
        );
        for (const message of matches) {
          if (destination) messageFolders.set(message.id, destination);
          if (rule.markAsRead) message.isRead = true;
        }
        await route.fulfill({ json: { appliedCount: matches.length } });
        return;
      }
    }

    if (url.pathname === "/api/folders" && route.request().method() === "POST") {
      const { name } = route.request().postDataJSON() as { name: string };
      folderOrder.push(nextFolderId);
      folderIds.set(name, nextFolderId++);
      await route.fulfill({ status: 201 });
      return;
    }

    if (url.pathname === "/api/folders/order" && route.request().method() === "PUT") {
      folderOrder = (route.request().postDataJSON() as { ids: number[] }).ids;
      await route.fulfill({ status: 204 });
      return;
    }

    const dissolve = url.pathname.match(/^\/api\/folders\/(\d+)\/dissolve$/);
    if (dissolve && route.request().method() === "POST") {
      const sourceId = Number(dissolve[1]);
      const { targetId } = route.request().postDataJSON() as { targetId: number };
      const source = folderName(sourceId);
      const target = folderName(targetId);
      if (source && target) {
        moveFolderMembers(source, target);
        folderIds.delete(source);
        folderOrder = folderOrder.filter((id) => id !== sourceId);
        await route.fulfill({ status: 204 });
        return;
      }
    }

    const retention = url.pathname.match(/^\/api\/folders\/(\d+)\/retention$/);
    if (retention && route.request().method() === "PUT") {
      const id = Number(retention[1]);
      if (folderName(id)) {
        const { retentionDays } = route.request().postDataJSON() as { retentionDays: number | null };
        if (retentionDays === null) {
          folderRetention.delete(id);
        } else {
          folderRetention.set(id, retentionDays);
        }
        await route.fulfill({ status: 204 });
        return;
      }
    }

    const managedFolder = url.pathname.match(/^\/api\/folders\/(\d+)$/);
    if (managedFolder) {
      const id = Number(managedFolder[1]);
      const previous = folderName(id);
      if (previous) {
        folderIds.delete(previous);
        if (route.request().method() === "PUT") {
          const { name } = route.request().postDataJSON() as { name: string };
          moveFolderMembers(previous, name);
          folderIds.set(name, id);
        } else {
          moveFolderMembers(previous, "Inbox");
          folderOrder = folderOrder.filter((candidate) => candidate !== id);
        }
        await route.fulfill({ status: 204 });
        return;
      }
    }

    if (url.pathname === "/api/messages") {
      const { searchParams } = url;
      const folder =
        folderName(Number(searchParams.get("folderId"))) ??
        systemFolders.get(searchParams.get("systemFolder") ?? "") ??
        searchParams.get("folder");
      const term = searchParams.get("search") ?? "";
      const sort = searchParams.get("sort");
      const direction = searchParams.get("direction") === "asc" ? 1 : -1;
      const offset = Number(searchParams.get("offset") ?? 0);
      const pageSize = Number(searchParams.get("limit") ?? 25);
      const matches = messages
        .filter((message) => messageFolders.get(message.id) === folder && message.subject.includes(term))
        .sort((left, right) => {
          if (sort === "hasAttachments") {
            return direction * (Number(left.hasAttachments) - Number(right.hasAttachments));
          }
          if (sort === "sizeBytes") {
            if (left.sizeBytes === null) return right.sizeBytes === null ? 0 : 1;
            if (right.sizeBytes === null) return -1;
            return direction * (left.sizeBytes - right.sizeBytes);
          }
          const field = sort === "subject" || sort === "sender" ? sort : "receivedAt";
          return direction * (left[field] ?? "").localeCompare(right[field] ?? "");
        });
      await route.fulfill({
        json: { messages: matches.slice(offset, offset + pageSize), total: matches.length, pageSize }
      });
      return;
    }

    if (url.pathname === "/api/messages/folder" && route.request().method() === "PUT") {
      const { messageIds, folderId } = route.request().postDataJSON() as { messageIds: number[]; folderId: number };
      for (const id of messageIds) messageFolders.set(id, folderName(folderId)!);
      await route.fulfill({ status: 204 });
      return;
    }

    if (url.pathname === "/api/messages/read" && route.request().method() === "PUT") {
      const { messageIds, isRead } = route.request().postDataJSON() as { messageIds: number[]; isRead: boolean };
      for (const message of messages) {
        if (messageIds.includes(message.id)) message.isRead = isRead;
      }
      await route.fulfill({ status: 204 });
      return;
    }

    const assignment = url.pathname.match(/^\/api\/messages\/(\d+)\/folder$/);
    if (assignment && route.request().method() === "PUT") {
      const { folderId } = route.request().postDataJSON() as { folderId: number };
      messageFolders.set(Number(assignment[1]), folderName(folderId)!);
      await route.fulfill({ status: 204 });
      return;
    }

    const read = url.pathname.match(/^\/api\/messages\/(\d+)\/read$/);
    if (read && ["PUT", "DELETE"].includes(route.request().method())) {
      const message = messages.find((item) => item.id === Number(read[1]));
      if (message) {
        message.isRead = route.request().method() === "PUT";
        await route.fulfill({ status: 204 });
        return;
      }
    }

    if (url.pathname === "/api/compose/new" && route.request().method() === "GET") {
      await route.fulfill({
        json: {
          to: "",
          cc: "",
          bcc: "",
          subject: "",
          body: "",
          attachments: [],
          canSend: true
        }
      });
      return;
    }

    if (url.pathname === "/api/compose/new" && route.request().method() === "POST") {
      await route.fulfill({ status: 204 });
      return;
    }

    const compose = url.pathname.match(/^\/api\/messages\/1\/compose\/(reply|forward)$/);
    if (compose && route.request().method() === "GET") {
      const reply = compose[1] === "reply";
      await route.fulfill({
        json: {
          to: reply ? "antwort@example.test" : "",
          cc: "",
          bcc: "",
          subject: reply ? "Re: Garten Plan" : "Fwd: Garten Plan",
          body: reply ? "\n\n> Beispiel" : "\n\nWeitergeleitete Nachricht\nBeispiel",
          attachments: reply ? [] : testAttachments,
          canSend: true
        }
      });
      return;
    }

    if (compose && route.request().method() === "POST") {
      await route.fulfill({ status: 204 });
      return;
    }

    const deleted = url.pathname.match(/^\/api\/messages\/(\d+)\/trash$/);
    if (deleted && route.request().method() === "PUT") {
      messageFolders.set(Number(deleted[1]), trashFolder);
      await route.fulfill({ status: 204 });
      return;
    }

    const opened = url.pathname.match(/^\/api\/messages\/(\d+)$/);
    if (opened && route.request().method() === "GET") {
      const message = messages.find((item) => item.id === Number(opened[1]));
      if (message) {
        await route.fulfill({
          json: {
            message,
            recipients: "Test",
            body: "Termin (https://example.test/termine). javascript:alert(1)",
            folder: messageFolders.get(message.id),
            folderId: folderIds.get(messageFolders.get(message.id)!),
            folderType: folderType(messageFolders.get(message.id)),
            attachments: message.id === 1 ? testAttachments : [],
            attachmentsPending: false,
            fileTypeIconsAvailable: true
          }
        });
        return;
      }
    }

    const formatted = url.pathname.match(/^\/api\/messages\/(\d+)\/html$/);
    if (
      formatted &&
      route.request().method() === "GET" &&
      messages.some((message) => message.id === Number(formatted[1]))
    ) {
      await route.fulfill({
        contentType: "text/html; charset=utf-8",
        body: "<!DOCTYPE html><html><body><p>Formatierte Mail</p></body></html>"
      });
      return;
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
  const inboxRequest = page.waitForRequest((request) => {
    const url = new URL(request.url());
    return url.pathname === "/api/messages" && url.searchParams.get("systemFolder") === "inbox";
  });
  await page.goto("/");
  await expect(page.locator('link[rel="icon"]')).toHaveAttribute("href", "/favicon.svg");
  await inboxRequest;
  await expect(folder(page, "Inbox")).toHaveAttribute("aria-pressed", "true");
  await expect(folder(page, "Alle Nachrichten")).toHaveCount(0);
  await folder(page, "Haus").click();
  await page.getByRole("link", { name: "MailStorage Startseite" }).click();
  await expect(folder(page, "Inbox")).toHaveAttribute("aria-pressed", "true");
});

test("emphasizes unread folder counts and large mail sizes", async ({ page }) => {
  await page.goto("/");
  const inboxUnread = folder(page, "Inbox").locator(".folder-unread");
  await expect(inboxUnread).toHaveText("1");
  await expect(inboxUnread).toHaveCSS("font-weight", "700");
  await expect(folder(page, "Inbox").locator(".folder-name")).toHaveCSS("font-weight", "700");
  await expect(folder(page, "Gesendet").locator(".folder-unread")).toHaveCSS("font-weight", "400");
  await expect(folder(page, "Gesendet").locator(".folder-name")).toHaveCSS("font-weight", "400");
  const largeSize = page.getByRole("row", { name: /Neue Mail/ }).locator(".message-size");
  await expect(largeSize).toHaveText("1,5 MB");
  await expect(largeSize).toHaveCSS("font-weight", "700");

  await folder(page, "Haus").click();
  await expect(folder(page, "Haus").locator(".folder-unread")).toHaveCSS("font-weight", "700");
  const smallSize = page.getByRole("row", { name: /Regal/ }).locator(".message-size");
  await expect(smallSize).toHaveText("800 B");
  await expect(smallSize).toHaveCSS("font-weight", "400");
});

test("reloads messages when the server sends a messages-changed event", async ({ page }) => {
  let events = 0;
  await page.route("**/api/events", async (route) => {
    events++;
    await route.fulfill({
      status: 200,
      headers: { "Content-Type": "text/event-stream", "Cache-Control": "no-cache" },
      body: "retry: 60000\n\nevent: messages-changed\ndata: {}\n\n"
    });
  });
  let messageRequests = 0;
  page.on("request", (request) => {
    if (new URL(request.url()).pathname === "/api/messages") messageRequests++;
  });
  await page.goto("/");
  await expect.poll(() => events).toBeGreaterThan(0);
  await expect.poll(() => messageRequests).toBeGreaterThanOrEqual(2);
});

test("shows the recipient column in the sent folder", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByRole("columnheader", { name: "Absender" })).toBeVisible();
  await folder(page, "Gesendet").click();
  await expect(page.getByRole("columnheader", { name: "Empfänger" })).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Absender" })).toHaveCount(0);
  await expect(page.getByRole("row", { name: /Gesendete Mail/ })).toContainText("empfaenger@example.test");
});

test("shows attachments in a dropdown and opens files or saves all as ZIP", async ({ page }) => {
  const fileRequests: string[] = [];
  page.context().on("request", (request) => {
    if (/\/api\/messages\/\d+\/attachments(?:\/|\.zip)/.test(request.url())) {
      fileRequests.push(request.url());
    }
  });
  await page.goto("/?folder=Haus");
  await page.getByRole("button", { name: /Garten Plan/ }).click();
  const trigger = page.getByRole("button", { name: "Anhänge", exact: true });
  await expect(trigger).toBeVisible();
  await expect(trigger).toHaveAttribute("title", "Anhänge");
  await expect(trigger).toContainText("Anhänge");
  await expect(trigger.locator("svg.button-icon")).toBeVisible();
  const deleteButton = page.getByRole("button", { name: "Löschen", exact: true });
  expect((await trigger.boundingBox())!.x).toBeGreaterThan((await deleteButton.boundingBox())!.x);
  await expect(page.locator("mail-attachment-list")).toHaveCSS("border-left-width", "0px");
  await expect(page.locator(".message-attachments")).toHaveCount(0);

  await trigger.click();
  const menu = page.getByRole("menu", { name: "Anhänge" });
  await expect(menu).toBeVisible();
  await trigger.click();
  await expect(menu).toBeHidden();
  await trigger.click();
  await expect(menu).toBeVisible();
  await page.locator(".message-detail-header h2").click();
  await expect(menu).toBeHidden();
  await trigger.click();
  await expect(menu).toBeVisible();
  const items = menu.getByRole("menuitem");
  await expect(items).toHaveCount(testAttachments.length + 1);
  await expect(items.last()).toHaveText("Alle als ZIP speichern");
  await expect(menu.locator("hr.attachment-menu-separator + a")).toHaveText("Alle als ZIP speichern");
  await expect(menu.locator(".attachment-name")).toHaveText(testAttachments.map((file) => file.name));

  const text = menu.getByRole("menuitem", { name: "Hinweise.txt", exact: true });
  const zip = menu.getByRole("menuitem", { name: "Archiv.zip", exact: true });
  await expect(text).toBeFocused();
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
  await expect(menu.getByRole("menuitem", { name: "Rechnung.pdf" }).locator(".attachment-icon")).toHaveText("PDF");

  await page.keyboard.press("Escape");
  await expect(menu).toBeHidden();
  await expect(trigger).toBeFocused();
  expect(fileRequests).toHaveLength(0);

  await trigger.click();
  const previewEvent = page.waitForEvent("popup");
  await menu.getByRole("menuitem", { name: "Hinweise.txt", exact: true }).click();
  const preview = await previewEvent;
  await expect(preview.getByText("Anhangsvorschau")).toBeVisible();
  await preview.close();

  await trigger.click();
  const allEvent = page.waitForEvent("download");
  await menu.getByRole("menuitem", { name: "Alle als ZIP speichern" }).click();
  expect((await allEvent).suggestedFilename()).toBe("Anhaenge-1.zip");
});

test("combines a folder with text search, preserves sorting on reload, and moves mail between folders by dragging", async ({
  page
}) => {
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
  await expect(page.getByRole("status")).toContainText("Nachricht nach „Ebay“ verschoben.");
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toHaveCount(0);
  await expect(folder(page, "Haus").locator(".folder-count")).toHaveText("0 / 1");
  await folder(page, "Ebay").click();
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /Garten Markt/ })).toBeVisible();
});

test("opening a message marks it read and makes only web or mail links clickable", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  const subject = page.getByRole("button", { name: /Garten Plan/ });
  const hausCount = folder(page, "Haus").locator(".folder-count");
  const inboxCount = folder(page, "Inbox").locator(".folder-count");
  await expect(hausCount).toHaveText("1 / 2");
  await expect(inboxCount).toHaveText("1 / 1");
  const baselines = await folder(page, "Haus")
    .locator(".folder-label")
    .evaluate((label) => {
      return Array.from(label.children, (element) => {
        const marker = document.createElement("span");
        marker.style.cssText = "display:inline-block;width:0;height:0";
        element.append(marker);
        const position = marker.getBoundingClientRect().top;
        marker.remove();
        return position;
      });
    });
  expect(baselines[0]).toBe(baselines[1]);
  await expect(folder(page, "Papierkorb").locator(".folder-count")).toHaveText("0 / 0");
  await expect(subject).toHaveCSS("font-weight", "650");
  await expect(page.getByRole("button", { name: "Regal" })).toHaveCSS("font-weight", "400");

  const saved = page.waitForResponse((response) => response.url().endsWith("/messages/1/read") && response.ok());
  await subject.click();
  const metaDetails = page.locator(".message-detail-meta");
  await expect(metaDetails).not.toHaveJSProperty("open", true);
  await expect(metaDetails.locator("summary")).toContainText("Ada");
  await expect(metaDetails.locator("summary")).toContainText("Details");
  await expect(page.locator(".message-detail-header")).toHaveCSS("border-bottom-width", "0px");
  await metaDetails.locator("summary").click();
  await expect(metaDetails).toHaveJSProperty("open", true);
  const size = page
    .locator(".message-meta dt")
    .filter({ hasText: /^Größe$/ })
    .locator("+ dd");
  await expect(size).toHaveText("2,4 kB");
  await expect(size).toHaveAttribute("title", "2400 B");
  await expect(page.locator(".detail-view-card")).toHaveCSS("overflow", "hidden");
  await expect(
    page.locator(".message-detail-header .detail-actions").getByRole("button", { name: /Zur Nachrichtenliste/ })
  ).toBeVisible();
  await expect(page.locator("iframe.message-html-frame")).toBeVisible();
  await expect(page.locator(".message-body")).toHaveCount(0);
  const headerTop = (await page.locator(".message-detail-header").boundingBox())!.y;
  await page.locator(".message-detail-content").evaluate((content) => {
    content.scrollTop = content.scrollHeight;
  });
  expect(Math.abs((await page.locator(".message-detail-header").boundingBox())!.y - headerTop)).toBeLessThan(1);
  await page.getByRole("button", { name: "Textansicht", exact: true }).click();
  const bodyLink = page.getByRole("link", { name: "https://example.test/termine" });
  await expect(bodyLink).toHaveAttribute("href", "https://example.test/termine");
  await expect(bodyLink).toHaveAttribute("target", "_blank");
  await expect(page.locator(".message-body")).toContainText("javascript:alert(1)");
  await expect(page.locator(".message-body a")).toHaveCount(1);
  await saved;
  await expect(hausCount).toHaveText("0 / 2");
  await expect(inboxCount).toHaveText("1 / 1");
  await page.getByRole("button", { name: /Zur Nachrichtenliste/ }).click();
  await expect(subject).toHaveCSS("font-weight", "400");
  await page.reload();
  await expect(subject).toHaveCSS("font-weight", "400");
  await expect(hausCount).toHaveText("0 / 2");
});

test("styles message detail and compose editor for dark mode", async ({ page }) => {
  await page.emulateMedia({ colorScheme: "dark" });
  await page.goto("/?folderId=1");
  await page.getByRole("button", { name: /Garten Plan/ }).click();
  const detailCard = page.locator(".detail-card");
  await expect(detailCard).toHaveCSS("background-color", "rgb(24, 43, 36)");
  await expect(detailCard).toHaveCSS("color", "rgb(240, 248, 243)");
  const reply = page.getByRole("button", { name: "Antworten", exact: true });
  await expect(reply).toHaveCSS("background-color", "rgb(34, 55, 46)");
  await expect(reply).toHaveCSS("color", "rgb(223, 243, 232)");
  const attachmentTrigger = page.getByRole("button", { name: "Anhänge", exact: true });
  await expect(attachmentTrigger).toHaveCSS("background-color", "rgb(34, 55, 46)");
  await attachmentTrigger.click();
  const attachmentMenu = page.getByRole("menu", { name: "Anhänge" });
  await expect(attachmentMenu).toHaveCSS("background-color", "rgb(24, 43, 36)");
  await page.keyboard.press("Escape");
  await expect(page.locator("iframe.message-html-frame")).toHaveCSS("border-color", "rgb(54, 80, 71)");

  await reply.click();
  await expect(page.getByRole("heading", { name: "Antworten" })).toBeVisible();
  const composeCard = page.locator(".detail-card");
  await expect(composeCard).toHaveCSS("background-color", "rgb(24, 43, 36)");
  await expect(composeCard).toHaveCSS("color", "rgb(240, 248, 243)");
  const recipient = page.getByLabel("An", { exact: true });
  await expect(recipient).toHaveCSS("background-color", "rgb(16, 32, 25)");
  await expect(recipient).toHaveCSS("color", "rgb(240, 248, 243)");
  await expect(page.getByLabel("Nachricht", { exact: true })).toHaveCSS("background-color", "rgb(16, 32, 25)");
  await expect(page.locator(".compose-dropzone")).toHaveCSS("background-color", "rgb(33, 55, 46)");
  await page.getByRole("button", { name: "Emoji auswählen" }).click();
  await expect(page.locator(".emoji-picker")).toHaveCSS("background-color", "rgb(24, 43, 36)");
  await expect(page.locator(".emoji-search")).toHaveCSS("background-color", "rgb(16, 32, 25)");
});

test("moves a message to another folder from the detail action menu", async ({ page }) => {
  await page.goto("/?folder=Haus");
  await page.getByRole("button", { name: /Garten Plan/ }).click();
  const move = page.getByRole("button", { name: "In Ordner verschieben", exact: true });
  await expect(move).toHaveAttribute("title", "In Ordner verschieben");
  await expect(move.locator("svg.button-icon")).toBeVisible();
  await move.click();
  const menu = page.getByRole("menu", { name: "In Ordner verschieben" });
  await expect(menu).toBeVisible();
  await expect(menu.getByRole("menuitem")).toHaveText(["Inbox", "Ebay", "Gesendet"]);
  await move.click();
  await expect(menu).toBeHidden();
  await move.click();
  await expect(menu).toBeVisible();
  await page.locator(".message-detail-header h2").click();
  await expect(menu).toBeHidden();
  await move.click();
  await expect(menu).toBeVisible();
  await page.frameLocator("iframe.message-html-frame").locator("body").click();
  await expect(menu).toBeHidden();
  await move.click();
  await expect(menu).toBeVisible();
  const moved = page.waitForRequest(
    (request) => request.method() === "PUT" && request.url().endsWith("/api/messages/1/folder")
  );
  await menu.getByRole("menuitem", { name: "Ebay", exact: true }).click();
  expect((await moved).postDataJSON()).toEqual({ folderId: 2 });
  await expect(menu).toBeHidden();
  await expect(move).toBeFocused();
});

test("opens message detail when clicking anywhere on a list row", async ({ page }) => {
  await page.goto("/?folder=Haus");
  const row = page.getByRole("row", { name: /Garten Plan/ });
  await row.getByRole("checkbox").check();
  await expect(page.getByRole("heading", { name: "Garten Plan", exact: true })).toHaveCount(0);
  await row.getByText("Ada", { exact: true }).click();
  await expect(page.getByRole("heading", { name: "Garten Plan", exact: true })).toBeVisible();
});

test("fills formatted content to the bottom for messages without attachments", async ({ page }) => {
  await page.setViewportSize({ width: 1000, height: 600 });
  await page.goto("/?folder=Haus");
  await page.getByRole("button", { name: "Regal" }).click();
  const content = page.locator(".message-detail-content");
  const frame = page.locator("iframe.message-html-frame");
  await expect(frame).toBeVisible();
  await expect(page.getByRole("button", { name: "Anhänge", exact: true })).toHaveCount(0);
  const contentBox = (await content.boundingBox())!;
  const frameBox = (await frame.boundingBox())!;
  const bottomPadding = await content.evaluate((element) => parseFloat(getComputedStyle(element).paddingBottom));
  expect(Math.abs(contentBox.y + contentBox.height - bottomPadding - frameBox.y - frameBox.height)).toBeLessThan(2);
  const main = page.getByRole("main");
  const mainBox = (await main.boundingBox())!;
  const cardBox = (await page.locator(".detail-view-card").boundingBox())!;
  const mainPaddingBottom = await main.evaluate((element) => parseFloat(getComputedStyle(element).paddingBottom));
  expect(Math.abs(cardBox.y + cardBox.height - (mainBox.y + mainBox.height - mainPaddingBottom))).toBeLessThan(2);
});

test("offers reply and forward in the message detail view", async ({ page }) => {
  await page.goto("/?folderId=1");
  await page.getByRole("button", { name: /Garten Plan/ }).click();
  const reply = page.getByRole("button", { name: "Antworten", exact: true });
  await expect(reply).toBeVisible();
  await expect(reply).toHaveAttribute("title", "Antworten");
  await expect(reply).toHaveText("");
  await expect(reply.locator("svg.button-icon")).toBeVisible();
  await expect(reply.locator("svg.button-icon path").first()).toHaveJSProperty(
    "namespaceURI",
    "http://www.w3.org/2000/svg"
  );
  const forward = page.getByRole("button", { name: "Weiterleiten", exact: true });
  await expect(forward).toBeVisible();
  await expect(forward).toHaveAttribute("title", "Weiterleiten");
  await expect(forward.locator("svg.button-icon")).toBeVisible();
  const originalLink = page.getByRole("link", { name: "Original als .eml laden" });
  await expect(originalLink).toHaveAttribute("title", "Original als .eml laden");
  await expect(originalLink.locator("svg.button-icon")).toBeVisible();
  await expect(page.getByRole("button", { name: "Löschen", exact: true })).toHaveAttribute("title", "Löschen");
  await expect(page.getByRole("button", { name: "Löschen", exact: true }).locator("svg.button-icon")).toBeVisible();
  const back = page
    .locator(".message-detail-header .detail-actions")
    .getByRole("button", { name: /Zur Nachrichtenliste/ });
  await expect(back).toBeVisible();
  await expect(back).toHaveAttribute("title", "Zur Nachrichtenliste");
  await expect(back.locator("svg.button-icon")).toBeVisible();
  const textToggle = page.getByRole("button", { name: "Textansicht", exact: true });
  await expect(textToggle).toHaveAttribute("title", "Textansicht");
  await expect(textToggle.locator("svg.button-icon")).toBeVisible();
  const htmlFrame = page.locator("iframe.message-html-frame");
  await expect(htmlFrame).toBeVisible();
  await expect(htmlFrame).toHaveAttribute("src", "/api/messages/1/html");
  await expect(htmlFrame).toHaveAttribute("sandbox", "allow-popups allow-popups-to-escape-sandbox");
  await expect(page.frameLocator("iframe.message-html-frame").getByText("Formatierte Mail")).toBeVisible();
  await expect(page.locator(".message-body")).toHaveCount(0);
  await textToggle.click();
  await expect(htmlFrame).toHaveCount(0);
  await expect(page.locator(".message-body")).toBeVisible();
  const formatted = page.getByRole("button", { name: "Formatierte Ansicht", exact: true });
  await expect(formatted).toHaveAttribute("title", "Formatierte Ansicht");
  await expect(formatted.locator("svg.button-icon")).toBeVisible();
  await formatted.click();
  await expect(htmlFrame).toBeVisible();
  await reply.click();
  await expect(page.getByRole("heading", { name: "Antworten" })).toBeVisible();
  await expect(page.getByLabel("An", { exact: true })).toHaveValue("antwort@example.test");
});

test("uses a message row menu to change read status and compose reply and forward inside MailStorage", async ({
  page
}) => {
  await page.emulateMedia({ colorScheme: "dark" });
  await page.goto("/?folder=Haus");
  const row = page.getByRole("row", { name: /Garten Plan/ });
  const subject = row.getByRole("button");
  const menu = page.getByRole("menu", { name: "Nachrichtenaktionen" });
  const count = folder(page, "Haus").locator(".folder-count");

  await row.getByText("Ada", { exact: true }).click({ button: "right" });
  await expect(menu).toHaveCSS("background-color", "rgb(255, 255, 255)");
  await expect(menu.getByRole("menuitem", { name: "Antworten" })).toHaveCSS("color", "rgb(23, 38, 32)");
  await menu.getByRole("menuitem", { name: "Als gelesen markieren", exact: true }).click();
  await expect(subject).toHaveCSS("font-weight", "400");
  await expect(count).toHaveText("0 / 2");
  await subject.press("Shift+F10");
  await menu.getByRole("menuitem", { name: "Als ungelesen markieren", exact: true }).click();
  await expect(subject).toHaveCSS("font-weight", "650");
  await expect(count).toHaveText("1 / 2");
  await page.reload();
  await expect(subject).toHaveCSS("font-weight", "650");

  await subject.press("Shift+F10");
  await menu.getByRole("menuitem", { name: "Antworten" }).click();
  await expect(page.getByRole("heading", { name: "Antworten" })).toBeVisible();
  await expect(page.getByLabel("An", { exact: true })).toHaveValue("antwort@example.test");
  await expect(page.getByLabel("Betreff")).toHaveValue("Re: Garten Plan");
  await expect(page.getByLabel("Nachricht", { exact: true })).toHaveValue("\n\n> Beispiel");
  await page.getByRole("button", { name: "Abbrechen", exact: true }).click();
  await page.getByRole("button", { name: "Verwerfen", exact: true }).click();
  await expect(subject).toHaveCSS("font-weight", "650");

  await subject.press("Shift+F10");
  await menu.getByRole("menuitem", { name: "Weiterleiten" }).click();
  await expect(page.getByLabel("An", { exact: true })).toHaveValue("");
  await expect(page.getByLabel("Cc", { exact: true })).toHaveCount(0);
  await expect(page.getByLabel("Bcc", { exact: true })).toHaveCount(0);
  await expect(page.getByLabel("Betreff")).toHaveValue("Fwd: Garten Plan");
  await expect(page.getByRole("region", { name: "Anhänge" })).toContainText("Archiv.zip");
  await page.getByLabel("An", { exact: true }).fill("ziel@example.test");
  await page.getByRole("button", { name: "Cc hinzufügen", exact: true }).click();
  await page.getByRole("button", { name: "Bcc hinzufügen", exact: true }).click();
  await page.getByLabel("Cc", { exact: true }).fill("kopie@example.test");
  await page.getByLabel("Bcc", { exact: true }).fill("blind@example.test");
  await page.getByLabel("Nachricht", { exact: true }).fill("Meine Weiterleitung");
  const sent = page.waitForRequest(
    (request) => request.method() === "POST" && request.url().endsWith("/compose/forward")
  );
  await page.getByRole("button", { name: "Senden", exact: true }).click();
  expect((await sent).postDataJSON()).toEqual({
    to: "ziel@example.test",
    cc: "kopie@example.test",
    bcc: "blind@example.test",
    subject: "Fwd: Garten Plan",
    body: "Meine Weiterleitung",
    attachments: []
  });
  await expect(page.getByRole("status")).toHaveText("Mail gesendet.");
  await expect(subject).toBeVisible();
});

test("writes a new mail with cc, bcc, dropped attachments and confirms cancelling", async ({ page }) => {
  await page.goto("/");
  const search = page.getByRole("searchbox", { name: "Archiv durchsuchen" });
  const newMail = page.getByRole("button", { name: "Neue E-Mail schreiben" });
  const searchBox = (await search.boundingBox())!;
  const buttonBox = (await newMail.boundingBox())!;
  expect(buttonBox.x).toBeGreaterThan(searchBox.x + searchBox.width);

  await newMail.click();
  await expect(page.getByRole("heading", { name: "Neue E-Mail" })).toBeVisible();
  await expect(page.getByLabel("Cc", { exact: true })).toHaveCount(0);
  await expect(page.getByLabel("Bcc", { exact: true })).toHaveCount(0);
  await page.getByLabel("An", { exact: true }).fill("empfaenger@example.test");
  await page.getByRole("button", { name: "Cc hinzufügen", exact: true }).click();
  await page.getByRole("button", { name: "Bcc hinzufügen", exact: true }).click();
  await page.getByRole("button", { name: "Bcc entfernen", exact: true }).click();
  await expect(page.getByLabel("Bcc", { exact: true })).toHaveCount(0);
  await page.getByRole("button", { name: "Bcc hinzufügen", exact: true }).click();
  await page.getByLabel("Cc", { exact: true }).fill("kopie@example.test");
  await page.getByLabel("Bcc", { exact: true }).fill("blind@example.test");
  await page.getByLabel("Betreff").fill("Neue Nachricht");
  await page.getByLabel("Nachricht", { exact: true }).fill("Hallo zusammen");

  await page.getByRole("region", { name: "Anhänge" }).evaluate((element) => {
    const dataTransfer = new DataTransfer();
    dataTransfer.items.add(new File(["Inhalt"], "Notiz.txt", { type: "text/plain" }));
    element.dispatchEvent(new DragEvent("dragover", { bubbles: true, cancelable: true, dataTransfer }));
    element.dispatchEvent(new DragEvent("drop", { bubbles: true, cancelable: true, dataTransfer }));
  });
  await expect(page.getByRole("region", { name: "Anhänge" })).toContainText("Notiz.txt");

  const sent = page.waitForRequest(
    (request) => request.method() === "POST" && request.url().endsWith("/api/compose/new")
  );
  await page.getByRole("button", { name: "Senden", exact: true }).click();
  expect((await sent).postDataJSON()).toEqual({
    to: "empfaenger@example.test",
    cc: "kopie@example.test",
    bcc: "blind@example.test",
    subject: "Neue Nachricht",
    body: "Hallo zusammen",
    attachments: [{ name: "Notiz.txt", contentBase64: "SW5oYWx0" }]
  });
  await expect(page.getByRole("status")).toHaveText("Mail gesendet.");

  await newMail.click();
  await expect(page.getByRole("heading", { name: "Neue E-Mail" })).toBeVisible();
  await page.getByLabel("Betreff").fill("Nicht speichern");
  await page.getByRole("button", { name: "Abbrechen", exact: true }).click();
  const confirm = page.getByRole("dialog", { name: "Entwurf verwerfen?" });
  await expect(confirm).toBeVisible();
  await confirm.getByRole("button", { name: "Weiter bearbeiten" }).click();
  await expect(confirm).toBeHidden();
  await expect(page.getByLabel("Betreff")).toHaveValue("Nicht speichern");

  await page.getByRole("button", { name: "Abbrechen", exact: true }).click();
  await confirm.getByRole("button", { name: "Verwerfen" }).click();
  await expect(confirm).toBeHidden();
  await expect(page.getByRole("heading", { name: "Neue E-Mail" })).toHaveCount(0);
  await expect(page.getByRole("table", { name: "Nachrichten" })).toBeVisible();
});

test("inserts emojis from the visual picker at the cursor", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Neue E-Mail schreiben" }).click();
  const body = page.getByLabel("Nachricht", { exact: true });
  await body.fill("Hallo Welt");
  await body.evaluate((element) => {
    const textarea = element as HTMLTextAreaElement;
    textarea.focus();
    textarea.setSelectionRange(5, 5);
  });
  await page.getByRole("button", { name: "Emoji auswählen" }).click();
  const picker = page.getByRole("dialog", { name: "Emoji auswählen" });
  await expect(picker).toBeVisible();
  const search = picker.getByRole("searchbox", { name: "Emojis suchen" });
  await search.fill("pizza");
  const pizza = picker.getByRole("button", { name: "Pizza", exact: true });
  await expect(pizza).toBeVisible();
  await expect(pizza).toHaveAttribute("title", "Pizza");
  await expect(picker.getByRole("button", { name: "Grinsendes Gesicht", exact: true })).toHaveCount(0);
  await pizza.click();
  await expect(body).toHaveValue("Hallo🍕 Welt");

  const subject = page.getByLabel("Betreff");
  await subject.fill("Gruß");
  await subject.evaluate((element) => {
    const input = element as HTMLInputElement;
    input.focus();
    input.setSelectionRange(4, 4);
  });
  if (!(await picker.isVisible())) {
    await page.getByRole("button", { name: "Emoji auswählen" }).click();
  }
  await picker.getByRole("button", { name: "Smileys", exact: true }).click();
  const grinning = picker.getByRole("button", { name: "Grinsendes Gesicht", exact: true });
  await expect(grinning).toHaveAttribute("title", "Grinsendes Gesicht");
  await grinning.click();
  await expect(subject).toHaveValue("Gruß😀");

  await search.fill("kein-treffer-xyz");
  await expect(picker.getByText("Keine Emojis gefunden.")).toBeVisible();
});

test("creates a rule with selected addresses, subject and body text from the message menu", async ({ page }) => {
  const mailRequests: string[] = [];
  page.on("request", (request) => {
    if (new URL(request.url()).pathname.startsWith("/api/messages/1")) mailRequests.push(request.url());
  });
  await page.goto("/?folderId=1");
  await page.getByRole("row", { name: /Garten Plan/ }).click({ button: "right" });
  await page.getByRole("menuitem", { name: "Regel erzeugen" }).click();
  await expect(page.getByRole("main", { name: "Regel-Verwaltung" })).toBeVisible();
  const suggestions = page.getByLabel("Aus der Mail übernehmen");
  await expect(suggestions.getByRole("option")).toContainText([
    "Vorschlag wählen",
    "Absender · ada@example.test",
    "Empfänger · garten@example.test",
    "Empfänger · team@example.test",
    "Betreff · Garten Plan"
  ]);
  await suggestions.selectOption({ label: "Absender · ada@example.test" });
  await suggestions.selectOption({ label: "Empfänger · team@example.test" });
  await suggestions.selectOption({ label: "Betreff · Garten Plan" });
  await page.getByText("Text aus der Mail übernehmen", { exact: true }).click();
  const excerpt = "geht es um\nden Garten";
  await page
    .getByRole("textbox", { name: "Mailtext", exact: true })
    .evaluate((textarea: HTMLTextAreaElement, value) => {
      const start = textarea.value.indexOf(value);
      textarea.focus();
      textarea.setSelectionRange(start, start + value.length);
    }, excerpt);
  await page.getByRole("button", { name: "Markierten Text übernehmen" }).click();
  await expect(page.getByRole("textbox", { name: "Wert für Bedingung 4" })).toHaveValue(excerpt);

  await page.getByRole("textbox", { name: "Regelname" }).fill("Gartentermine");
  await page.getByLabel("Zielordner").selectOption({ label: "Haus" });
  const saved = page.waitForRequest((request) => request.method() === "POST" && request.url().endsWith("/api/rules"));
  await page.getByRole("button", { name: "Regel speichern" }).click();
  const input = (await saved).postDataJSON() as MailRuleInput;
  expect(input.conditions).toEqual([
    { field: "sender", operator: "addressOrDomain", value: "ada@example.test" },
    { field: "recipient", operator: "addressOrDomain", value: "team@example.test" },
    { field: "subject", operator: "contains", value: "Garten Plan" },
    { field: "body", operator: "contains", value: excerpt }
  ]);
  await expect(page.locator(".managed-rule")).toContainText("Gartentermine");
  await expect(suggestions).toHaveCount(0);
  expect(mailRequests.map((url) => new URL(url).pathname)).toEqual(["/api/messages/1/rule-source"]);
});

test("moves a message from its folder into the trash and keeps the original available", async ({ page }) => {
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
  const tableTop = await table.evaluate((element) => element.getBoundingClientRect().top);
  await message.dragTo(trash);

  const notice = page.getByRole("status");
  await expect(notice).toHaveText("Nachricht in den Papierkorb verschoben.");
  await expect(notice).toHaveCSS("position", "fixed");
  await expect(notice).toHaveCSS("bottom", "16px");
  await expect(notice).toHaveCSS("right", "16px");
  expect(await table.evaluate((element) => element.getBoundingClientRect().top)).toBe(tableTop);
  await expect(message).toHaveCount(0);
  await expect(folder(page, "Haus").locator(".folder-count")).toHaveText("0 / 1");
  await expect(trash.locator(".folder-count")).toHaveText("1 / 1");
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
    "background-color",
    "rgba(0, 0, 0, 0)"
  );
  await expect(page.getByRole("main")).toHaveCSS("padding-left", "4px");
  await expect(page.getByRole("navigation", { name: "Ordner" }).getByRole("heading")).toHaveCount(0);
  await page.emulateMedia({ colorScheme: "light" });
  await expect(page.getByRole("banner")).toHaveCSS("background-color", "rgb(255, 255, 255)");
});

test("fills each page with complete rows at different window heights without scrolling", async ({ page }) => {
  const messages: ArchiveMessage[] = Array.from({ length: 90 }, (_, index) => ({
    id: index + 1,
    subject: `Nachricht ${index + 1} – ${"Ein langer Betreff ".repeat(20)}`,
    sender: `Absender ${index + 1}`,
    receivedAt: "2025-03-01T10:00:00Z",
    isRead: false,
    sizeBytes: 1200,
    hasAttachments: false
  }));
  await page.route(
    (url) => url.pathname === "/api/messages",
    async (route) => {
      const parameters = new URL(route.request().url()).searchParams;
      const offset = Number(parameters.get("offset") ?? 0);
      const pageSize = Number(parameters.get("limit") ?? 25);
      await route.fulfill({
        json: { messages: messages.slice(offset, offset + pageSize), total: messages.length, pageSize }
      });
    }
  );

  await page.setViewportSize({ width: 1917, height: 1014 });
  await page.goto("/");
  const rows = page.locator("tbody tr");
  const verifyCapacity = async () => {
    const card = page.locator(".list-card");
    const metrics = () =>
      card.evaluate((element) => {
        const table = element.querySelector("table")!;
        const row = table.querySelector("tbody tr")!;
        const pagination = element.querySelector(".pagination")!;
        const height = row.getBoundingClientRect().height;
        const available =
          element.getBoundingClientRect().height -
          2 -
          table.tHead!.getBoundingClientRect().height -
          pagination.getBoundingClientRect().height;
        return {
          spare: Math.round(available - table.tBodies[0].rows.length * height),
          rowHeight: height,
          overflow: Math.max(0, document.documentElement.scrollHeight - window.innerHeight)
        };
      });
    await expect
      .poll(async () => {
        const { spare, rowHeight, overflow } = await metrics();
        return spare >= 0 && spare < rowHeight && overflow === 0;
      })
      .toBe(true);
    await expect(rows.last()).toBeInViewport({ ratio: 1 });
    const pagination = page.locator(".pagination");
    await expect(pagination).toHaveCSS("height", "37px");
    const footer = (await pagination.boundingBox())!;
    const topBorder = await pagination.evaluate((element) => parseFloat(getComputedStyle(element).borderTopWidth));
    expect(page.viewportSize()!.height - (footer.y + footer.height)).toBeLessThan(9);
    for (const name of ["Zurück", "Weiter"]) {
      const button = pagination.getByRole("button", { name });
      await expect(button).toBeInViewport({ ratio: 1 });
      const bounds = (await button.boundingBox())!;
      expect(bounds.y - footer.y - topBorder).toBeCloseTo(6);
      expect(footer.y + footer.height - bounds.y - bounds.height).toBeCloseTo(6);
    }
  };
  await verifyCapacity();
  const tableHeader = page.locator(".message-table thead");
  expect((await tableHeader.boundingBox())!.height).toBeLessThan(31);
  const desktopCount = await rows.count();
  expect(desktopCount).toBeGreaterThan(25);
  const sidebarBackground = await page
    .locator(".sidebar")
    .evaluate((element) => getComputedStyle(element).backgroundColor);
  await expect(page.getByRole("main")).toHaveCSS("background-color", sidebarBackground);
  await expect(page.getByRole("table", { name: "Nachrichten" })).toHaveCSS("background-color", sidebarBackground);

  await page.getByRole("button", { name: "Weiter" }).click();
  await expect(rows.first()).toContainText(`Nachricht ${desktopCount + 1} –`);
  await expect(rows).toHaveCount(desktopCount);

  await page.setViewportSize({ width: 390, height: 540 });
  await verifyCapacity();
  expect(await rows.count()).toBeLessThan(25);
  const header = page.getByRole("columnheader", { name: "Betreff" });
  await expect(header).toBeInViewport({ ratio: 1 });
  await expect(page.getByRole("banner")).toBeInViewport({ ratio: 1 });
});

test("moves and changes read status for all marked mails on the visible page", async ({ page }) => {
  await page.goto("/?folderId=1");
  const garden = page.getByRole("row", { name: /Garten Plan/ });
  const shelf = page.getByRole("row", { name: /Regal/ });
  const selectAll = page.getByRole("checkbox", { name: "Alle sichtbaren Mails auswählen" });
  await garden.getByRole("checkbox").check();
  await expect(selectAll).toHaveJSProperty("indeterminate", true);
  await page
    .getByRole("columnheader")
    .filter({ has: selectAll })
    .click({ position: { x: 3, y: 3 } });
  await expect(selectAll).toBeChecked();
  await expect(shelf.getByRole("checkbox")).toBeChecked();

  await shelf.click({ button: "right" });
  await page.getByRole("menuitem", { name: "Als gelesen markieren" }).click();
  await expect(folder(page, "Haus").locator(".folder-count")).toHaveText("0 / 2");
  await shelf.click({ button: "right" });
  await page.getByRole("menuitem", { name: "Als ungelesen markieren" }).click();
  await expect(folder(page, "Haus").locator(".folder-count")).toHaveText("2 / 2");
  await expect(selectAll).toBeChecked();

  await shelf.dragTo(folder(page, "Ebay"));
  await expect(page.getByRole("status")).toHaveText("2 Nachrichten nach „Ebay“ verschoben.");
  await expect(folder(page, "Haus").locator(".folder-count")).toHaveText("0 / 0");
  await folder(page, "Ebay").click();
  await expect(garden).toBeVisible();
  await expect(shelf).toBeVisible();
  await expect(selectAll).not.toBeChecked();
});

test("shows attachments in their own sortable column", async ({ page }) => {
  await page.goto("/?folderId=1");
  const rows = page.locator("tbody tr");
  const header = page.getByRole("columnheader", { name: "Anhänge" });
  await expect(header.locator("+ th")).toHaveText(/Größe/);
  await expect(header).toHaveCSS("border-top-width", "0px");
  await expect(rows.first().getByRole("cell").nth(4)).toHaveCSS("border-top-width", "0px");
  await expect(rows.last().getByRole("cell").nth(4)).toHaveCSS("border-top-width", "0px");
  await header.getByRole("button").click();
  await expect(header).toHaveAttribute("aria-sort", "descending");
  await expect(rows.first().getByRole("img", { name: "Anhänge vorhanden" })).toBeVisible();
  await expect(rows.last().getByRole("img", { name: "Anhänge vorhanden" })).toHaveCount(0);
  await header.getByRole("button").click();
  await expect(header).toHaveAttribute("aria-sort", "ascending");
  await expect(rows.last().getByRole("img", { name: "Anhänge vorhanden" })).toBeVisible();
  await page.reload();
  await expect(header).toHaveAttribute("aria-sort", "ascending");
  await expect(rows.last()).toContainText("Garten Plan");
});

test("creates, renames and removes folders while keeping their messages in the archive", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await expect(page.getByRole("button", { name: /Zur Nachrichtenliste/ })).toHaveCount(0);
  await expect(page.getByRole("heading", { name: "Ordner verwalten" })).toHaveCount(0);
  const labelBeforeField = await page.locator('label[for="new-folder"]').evaluate((label) => {
    const labelBounds = label.getBoundingClientRect();
    const fieldBounds = document.getElementById("new-folder")!.getBoundingClientRect();
    return (
      labelBounds.right <= fieldBounds.left &&
      labelBounds.top < fieldBounds.bottom &&
      labelBounds.bottom > fieldBounds.top
    );
  });
  expect(labelBeforeField).toBe(true);
  await page.getByRole("textbox", { name: "Neuer Ordner" }).fill("Reisen");
  await page.getByRole("button", { name: "Anlegen" }).click();
  await expect(folder(page, "Reisen")).toBeVisible();

  await expect(page.getByRole("menu")).toHaveCount(0);
  await expect(page.getByRole("columnheader", { name: "Name" })).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Anzahl" })).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Altersgrenze" })).toBeVisible();
  await expect(page.getByRole("columnheader", { name: "Aktionen" })).toBeVisible();
  const hausCells = page.getByRole("row", { name: /Haus/ }).locator("td");
  for (const index of [0, 1, 2]) {
    await expect(hausCells.nth(index)).toHaveCSS("vertical-align", "middle");
  }
  const tableWidth = await page.getByRole("table", { name: "Ordner verwalten" }).evaluate((table) => ({
    table: table.getBoundingClientRect().width,
    card: table.closest(".detail-card")!.getBoundingClientRect().width
  }));
  expect(tableWidth.table).toBeLessThan(tableWidth.card - 100);
  await page.getByRole("button", { name: "Aktionen für Haus" }).click();
  await page.getByRole("menuitem", { name: "Umbenennen" }).click();
  await page.getByRole("textbox", { name: "Name für Haus" }).fill("Zuhause");
  await page.getByRole("button", { name: "Speichern" }).click();
  await folder(page, "Zuhause").click();
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();

  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await page.getByRole("button", { name: "Aktionen für Zuhause" }).click();
  await page.getByRole("menuitem", { name: "Entfernen" }).click();
  await page.getByRole("button", { name: "Ordner entfernen", exact: true }).click();
  await expect(folder(page, "Zuhause")).toHaveCount(0);
  await expect(page).toHaveURL(/[?&]systemFolder=inbox(?:&|$)/);
  await folder(page, "Inbox").click();
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
});

test("keeps folder and rule forms fixed while only their tables scroll", async ({ page }) => {
  await page.setViewportSize({ width: 1000, height: 560 });
  await page.goto("/");
  await page.evaluate(async () => {
    for (let index = 0; index < 25; index++) {
      await fetch("/api/folders", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({ name: `Ordner ${String(index).padStart(2, "0")}` })
      });
    }
    for (let index = 0; index < 25; index++) {
      await fetch("/api/rules", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          name: `Regel ${String(index).padStart(2, "0")}`,
          accountId: null,
          targetFolderId: 1,
          markAsRead: false,
          isEnabled: true,
          conditions: [{ field: "subject", operator: "contains", value: `Betreff ${index}` }]
        })
      });
    }
  });

  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  const folderForm = page.locator(".folder-editor");
  const folderTable = page.locator(".managed-folder-table-wrapper");
  await expect(folderTable.locator(".managed-folder")).toHaveCount(30);
  await expect.poll(() => folderTable.evaluate((table) => table.scrollHeight > table.clientHeight)).toBe(true);
  const folderFormTop = (await folderForm.boundingBox())!.y;
  await folderTable.evaluate((table) => {
    table.scrollTop = table.scrollHeight;
  });
  expect(Math.abs((await folderForm.boundingBox())!.y - folderFormTop)).toBeLessThan(1);
  await expect(folderForm.getByRole("textbox", { name: "Neuer Ordner" })).toBeVisible();
  const folderCard = await page.locator(".manager-card").evaluate((card) => ({
    overflow: getComputedStyle(card).overflowY,
    scrollHeight: card.scrollHeight,
    clientHeight: card.clientHeight
  }));
  expect(folderCard.overflow).toBe("hidden");
  expect(folderCard.scrollHeight).toBeLessThanOrEqual(folderCard.clientHeight + 1);

  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  const ruleForm = page.locator(".rule-form");
  const ruleTable = page.locator(".managed-rule-table-wrapper");
  await expect(ruleTable.locator(".managed-rule")).toHaveCount(25);
  await expect.poll(() => ruleTable.evaluate((table) => table.scrollHeight > table.clientHeight)).toBe(true);
  const ruleFormTop = (await ruleForm.boundingBox())!.y;
  await ruleTable.evaluate((table) => {
    table.scrollTop = table.scrollHeight;
  });
  expect(Math.abs((await ruleForm.boundingBox())!.y - ruleFormTop)).toBeLessThan(1);
  await expect(ruleForm.getByRole("textbox", { name: "Regelname" })).toBeVisible();
  const ruleCard = await page.locator(".manager-card").evaluate((card) => ({
    overflow: getComputedStyle(card).overflowY,
    scrollHeight: card.scrollHeight,
    clientHeight: card.clientHeight
  }));
  expect(ruleCard.overflow).toBe("hidden");
  expect(ruleCard.scrollHeight).toBeLessThanOrEqual(ruleCard.clientHeight + 1);
});

test("matches folder and rule row heights and stripes alternating rows", async ({ page }) => {
  await page.goto("/");
  await page.evaluate(async () => {
    for (const name of ["Alpha", "Beta"]) {
      await fetch("/api/rules", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          name,
          accountId: null,
          targetFolderId: 1,
          markAsRead: false,
          isEnabled: true,
          conditions: [{ field: "subject", operator: "contains", value: "x" }]
        })
      });
    }
  });

  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  const ruleRows = page.locator(".managed-rule-table .managed-rule");
  await expect(ruleRows).toHaveCount(2);
  const ruleHeight = (await ruleRows.first().boundingBox())!.height;
  const rulePlain = await ruleRows.first().evaluate((row) => getComputedStyle(row).backgroundColor);
  const ruleStriped = await ruleRows.nth(1).evaluate((row) => getComputedStyle(row).backgroundColor);
  expect(ruleStriped).toBe("rgb(247, 250, 248)");
  expect(rulePlain).not.toBe(ruleStriped);

  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  const folderRows = page.locator(".managed-folder-table .managed-folder");
  await expect(folderRows).toHaveCount(5);
  const folderHeight = (await folderRows.first().boundingBox())!.height;
  const folderPlain = await folderRows.first().evaluate((row) => getComputedStyle(row).backgroundColor);
  const folderStriped = await folderRows.nth(1).evaluate((row) => getComputedStyle(row).backgroundColor);
  expect(Math.abs(folderHeight - ruleHeight)).toBeLessThanOrEqual(1);
  expect(folderStriped).toBe("rgb(247, 250, 248)");
  expect(folderPlain).not.toBe(folderStriped);
});

test("shows settings row actions only for the hovered or focused row", async ({ page }) => {
  await page.goto("/");
  await page.evaluate(async () => {
    for (const name of ["Alpha", "Beta"]) {
      await fetch("/api/rules", {
        method: "POST",
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          name,
          accountId: null,
          targetFolderId: 1,
          markAsRead: false,
          isEnabled: true,
          conditions: [{ field: "subject", operator: "contains", value: "x" }]
        })
      });
    }
  });

  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  const folderRows = page.locator(".managed-folder");
  const folderActions = page.locator(".managed-folder-actions");
  await expect(folderActions.nth(0)).toHaveCSS("opacity", "0");
  await folderRows.nth(0).hover();
  await expect(folderActions.nth(0)).toHaveCSS("opacity", "1");
  await expect(folderActions.nth(1)).toHaveCSS("opacity", "0");
  await folderActions.nth(1).getByRole("button").focus();
  await expect(folderActions.nth(1)).toHaveCSS("opacity", "1");

  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  const ruleRows = page.locator(".managed-rule");
  const ruleActions = page.locator(".managed-rule-table .managed-rule-actions");
  await expect(ruleActions.nth(0)).toHaveCSS("opacity", "0");
  await ruleRows.nth(0).hover();
  await expect(ruleActions.nth(0)).toHaveCSS("opacity", "1");
  await expect(ruleActions.nth(1)).toHaveCSS("opacity", "0");

  await page.getByRole("button", { name: "Konten", exact: true }).click();
  const accountRows = page.locator(".managed-account");
  const accountActions = page.locator(".managed-account-actions");
  await expect(accountActions.nth(0)).toHaveCSS("opacity", "0");
  await accountRows.nth(0).hover();
  await expect(accountActions.nth(0)).toHaveCSS("opacity", "1");
  await expect(accountActions.nth(1)).toHaveCSS("opacity", "0");
});

test("styles all settings views for dark mode and stripes account rows", async ({ page }) => {
  await page.emulateMedia({ colorScheme: "dark" });
  await page.goto("/");
  const card = page.locator(".settings-card");

  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await expect(card).toHaveCSS("background-color", "rgb(24, 43, 36)");
  await expect(card).toHaveCSS("color", "rgb(240, 248, 243)");
  await expect(page.getByRole("textbox", { name: "Neuer Ordner" })).toHaveCSS("background-color", "rgb(16, 32, 25)");
  await expect(page.locator(".managed-folder").nth(1)).toHaveCSS("background-color", "rgb(33, 55, 46)");

  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  await expect(card).toHaveCSS("background-color", "rgb(24, 43, 36)");
  await expect(page.getByRole("textbox", { name: "Regelname" })).toHaveCSS("background-color", "rgb(16, 32, 25)");
  await expect(page.getByRole("checkbox", { name: "Aktiv" })).toHaveCSS("accent-color", "rgb(76, 158, 128)");
  await expect(page.locator(".managed-rule-empty")).toHaveCSS("color", "rgb(189, 207, 197)");

  await page.getByRole("button", { name: "Konten", exact: true }).click();
  await expect(card).toHaveCSS("background-color", "rgb(24, 43, 36)");
  const accounts = page.locator(".managed-account");
  await expect(accounts.nth(1)).toHaveCSS("background-color", "rgb(33, 55, 46)");
  await expect(page.getByRole("button", { name: 'Konto "Privat" bearbeiten' })).toHaveCSS(
    "background-color",
    "rgb(34, 55, 46)"
  );
});

test("configures an optional folder retention limit in a dialog and keeps the trash default", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await expect(
    page
      .getByRole("row", { name: /Papierkorb/ })
      .locator("td")
      .nth(2)
  ).toHaveText("90 Tage");
  await expect(page.getByRole("row", { name: /Haus/ }).locator("td").nth(2)).toHaveText("keine");

  await page.getByRole("button", { name: "Aktionen für Haus" }).click();
  await expect(page.getByRole("menu", { name: "Aktionen für Haus" })).toBeVisible();
  await page.getByRole("menuitem", { name: "Altersgrenze setzen" }).click();
  const hausDialog = page.getByRole("dialog", { name: "Altersgrenze für Haus" });
  await expect(hausDialog).toBeVisible();
  const hausInput = hausDialog.getByLabel("Alter in Tagen");
  await expect(hausInput).toHaveAttribute("type", "text");
  await expect(hausInput).toHaveAttribute("inputmode", "numeric");
  await expect(hausInput).toHaveValue("");

  await hausDialog.getByRole("button", { name: "90 Tage" }).click();
  await expect(hausInput).toHaveValue("90");
  await hausDialog.getByRole("button", { name: "1 Jahr" }).click();
  await expect(hausInput).toHaveValue("365");
  await hausDialog.getByRole("button", { name: "30 Tage" }).click();
  await expect(hausInput).toHaveValue("30");
  const saved = page.waitForRequest(
    (request) => request.method() === "PUT" && request.url().endsWith("/api/folders/1/retention")
  );
  await hausDialog.getByRole("button", { name: "Übernehmen" }).click();
  expect((await saved).postDataJSON()).toEqual({ retentionDays: 30 });
  await expect(hausDialog).toBeHidden();
  await expect(page.getByRole("row", { name: /Haus/ }).locator("td").nth(2)).toHaveText("30 Tage");

  await page.getByRole("button", { name: "Aktionen für Haus" }).click();
  await page.getByRole("menuitem", { name: "Altersgrenze setzen" }).click();
  const reopenedHausDialog = page.getByRole("dialog", { name: "Altersgrenze für Haus" });
  const reopenedHausInput = reopenedHausDialog.getByLabel("Alter in Tagen");
  await expect(reopenedHausInput).toHaveValue("30");
  await reopenedHausInput.fill("1a2b3");
  await expect(reopenedHausInput).toHaveValue("123");
  await reopenedHausInput.fill("");
  const cleared = page.waitForRequest(
    (request) => request.method() === "PUT" && request.url().endsWith("/api/folders/1/retention")
  );
  await reopenedHausDialog.getByRole("button", { name: "Übernehmen" }).click();
  expect((await cleared).postDataJSON()).toEqual({ retentionDays: null });
  await expect(page.getByRole("row", { name: /Haus/ }).locator("td").nth(2)).toHaveText("keine");

  await page.getByRole("button", { name: "Aktionen für Haus" }).click();
  await page.getByRole("menuitem", { name: "Altersgrenze setzen" }).click();
  const invalidDialog = page.getByRole("dialog", { name: "Altersgrenze für Haus" });
  await invalidDialog.getByLabel("Alter in Tagen").fill("0");
  await invalidDialog.getByRole("button", { name: "Übernehmen" }).click();
  await expect(invalidDialog.getByRole("alert")).toContainText("ganze Zahl");
  await invalidDialog.getByRole("button", { name: "Abbrechen" }).click();
  await expect(invalidDialog).toBeHidden();

  await page.getByRole("button", { name: "Aktionen für Papierkorb" }).click();
  await page.getByRole("menuitem", { name: "Altersgrenze setzen" }).click();
  const trashDialog = page.getByRole("dialog", { name: "Altersgrenze für Papierkorb" });
  const trashInput = trashDialog.getByLabel("Alter in Tagen");
  await expect(trashInput).toHaveValue("90");
  await trashInput.fill("60");
  const savedTrash = page.waitForRequest(
    (request) => request.method() === "PUT" && request.url().endsWith("/api/folders/4/retention")
  );
  await trashDialog.getByRole("button", { name: "Übernehmen" }).click();
  expect((await savedTrash).postDataJSON()).toEqual({ retentionDays: 60 });
  await expect(trashDialog).toBeHidden();

  await folder(page, "Haus").click();
  const refreshed = page.waitForResponse(
    (response) => response.request().method() === "GET" && new URL(response.url()).pathname === "/api/folders"
  );
  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await refreshed;
  await expect(
    page
      .getByRole("row", { name: /Papierkorb/ })
      .locator("td")
      .nth(2)
  ).toHaveText("60 Tage");
  await page.getByRole("button", { name: "Aktionen für Papierkorb" }).click();
  await page.getByRole("menuitem", { name: "Altersgrenze setzen" }).click();
  await expect(
    page.getByRole("dialog", { name: "Altersgrenze für Papierkorb" }).getByLabel("Alter in Tagen")
  ).toHaveValue("60");
});

test("manages accounts under the settings section", async ({ page }) => {
  await page.goto("/");
  await expect(page.getByText("Einstellungen", { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Ordner", exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: "Regeln", exact: true })).toBeVisible();
  await page.getByRole("button", { name: "Konten", exact: true }).click();
  await expect(page.getByRole("main", { name: "Kontenverwaltung" })).toBeVisible();
  await expect(page.getByRole("heading", { name: "Konten", exact: true })).toHaveCount(0);
  await expect(page.getByRole("combobox", { name: "Kontotyp" })).toHaveCount(0);
  const accountTable = page.getByRole("table", { name: "Konten verwalten" });
  await expect(accountTable.getByRole("columnheader")).toHaveText([
    "Name",
    "Typ",
    "Posteingang",
    "Postausgang",
    "Letzter Abruf",
    "Aktionen"
  ]);
  const privat = page.locator(".managed-account").filter({
    has: page.locator(".managed-account-name", { hasText: "Privat" })
  });
  await expect(privat).toBeVisible();
  await expect(privat).toContainText("pop3.web.de:995");
  await expect(privat).toContainText("smtp.web.de:587");
  await expect(privat.locator(".managed-account-fetch")).toContainText(/.* Uhr.*No such host is known\./);

  await page.getByRole("button", { name: 'Konto "Privat" testen' }).click();
  await expect(privat.locator('.account-test-icon[data-status="ok"]')).toHaveAttribute("title", "POP3: erfolgreich");
  await expect(privat.locator('.account-test-icon[data-status="failed"]')).toHaveAttribute(
    "title",
    "SMTP: SMTP-Anmeldung fehlgeschlagen"
  );
  await expect(privat.locator(".managed-account-fetch")).not.toContainText("No such host is known.");
  await expect(privat.locator(".managed-account-fetch")).toHaveText(/.* Uhr$/);

  await page.getByLabel("Anzeigename").fill("Arbeit");
  await page.getByLabel("POP3-Server").fill("pop.arbeits.example");
  await page.getByLabel("POP3-Benutzername").fill("arbeit@example.test");
  const pollInterval = page.getByLabel("Abrufintervall (Minuten)");
  await expect(pollInterval).toHaveValue("15");
  await pollInterval.fill("5");
  const serverRetention = page.getByLabel("Aufbewahrung auf dem Server (Monate)");
  await expect(serverRetention).toHaveValue("3");
  await serverRetention.fill("6");
  await page.getByLabel("SMTP-Server").fill("smtp.arbeits.example");
  const created = page.waitForRequest(
    (request) => request.method() === "POST" && request.url().endsWith("/api/accounts")
  );
  await page.getByRole("button", { name: "Konto speichern" }).click();
  expect((await created).postDataJSON()).toMatchObject({
    displayName: "Arbeit",
    accountType: "pop3",
    pop3Host: "pop.arbeits.example",
    pop3Port: 995,
    pop3SocketOptions: "SslOnConnect",
    pop3UserName: "arbeit@example.test",
    pop3PollIntervalMinutes: 5,
    pop3RetentionMonths: 6,
    smtpHost: "smtp.arbeits.example",
    smtpPort: 587,
    smtpSocketOptions: "StartTls"
  });
  await expect(page.getByRole("button", { name: 'Konto "Arbeit" bearbeiten' })).toBeVisible();

  await page.getByRole("button", { name: 'Konto "Arbeit" bearbeiten' }).click();
  await expect(pollInterval).toHaveValue("5");
  await pollInterval.fill("30");
  await expect(serverRetention).toHaveValue("6");
  await serverRetention.clear();
  await page.getByLabel("Anzeigename").fill("Arbeit 2");
  const updated = page.waitForRequest(
    (request) => request.method() === "PUT" && request.url().endsWith("/api/accounts/3")
  );
  await page.getByRole("button", { name: "Konto aktualisieren" }).click();
  expect((await updated).postDataJSON()).toMatchObject({ pop3PollIntervalMinutes: 30, pop3RetentionMonths: 0 });
  await expect(page.getByRole("button", { name: 'Konto "Arbeit 2" bearbeiten' })).toBeVisible();
  await page.getByRole("button", { name: 'Konto "Arbeit 2" bearbeiten' }).click();
  await expect(pollInterval).toHaveValue("30");

  await page.getByRole("button", { name: 'Konto "Arbeit 2" löschen' }).click();
  const deleted = page.waitForRequest(
    (request) => request.method() === "DELETE" && request.url().endsWith("/api/accounts/3")
  );
  await page.getByRole("button", { name: "Endgültig löschen" }).click();
  await deleted;
  await expect(page.getByRole("button", { name: 'Konto "Arbeit 2" bearbeiten' })).toHaveCount(0);
});

test("renames an imported account without changing its type", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Konten", exact: true }).click();
  await page.getByRole("button", { name: 'Konto "Thunderbird" bearbeiten' }).click();
  await expect(page.getByRole("combobox", { name: "Kontotyp" })).toHaveCount(0);
  await expect(page.getByLabel("POP3-Server")).toHaveCount(0);
  await page.getByLabel("Anzeigename").fill("Thunderbird-Import");

  const updated = page.waitForRequest(
    (request) => request.method() === "PUT" && request.url().endsWith("/api/accounts/2")
  );
  await page.getByRole("button", { name: "Konto aktualisieren" }).click();
  expect((await updated).postDataJSON()).toMatchObject({
    accountType: "archive",
    displayName: "Thunderbird-Import",
    pop3Host: null
  });
  await expect(page.getByRole("button", { name: 'Konto "Thunderbird-Import" bearbeiten' })).toBeVisible();
  await expect(page.getByLabel("POP3-Server")).toBeVisible();
});

test("sorts folders alphabetically in management and rule targets", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  for (const name of ["zArchiv", "Änderungen"]) {
    await page.getByRole("textbox", { name: "Neuer Ordner" }).fill(name);
    await page.getByRole("button", { name: "Anlegen" }).click();
    await expect(folder(page, name)).toBeVisible();
  }

  const sortedNames = ["Änderungen", "Ebay", "Gesendet", "Haus", "Inbox", "Papierkorb", "zArchiv"];
  const folderTable = page.getByRole("table", { name: "Ordner verwalten" });
  await expect(folderTable.locator(".managed-folder-name")).toHaveText(sortedNames);
  await expect(page.locator(".folder-row .folder-name")).toHaveText([
    "Inbox",
    "Haus",
    "Ebay",
    "Gesendet",
    "zArchiv",
    "Änderungen"
  ]);

  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  await expect(page.getByLabel("Zielordner").locator("option")).toHaveText(["Keinen Zielordner", ...sortedNames]);
});

test("sorts rules by name after saving and renaming", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  const nameInput = page.getByRole("textbox", { name: "Regelname" });
  const rows = page.getByRole("table", { name: "Regeln verwalten" }).getByRole("rowheader");

  for (const name of ["Zahlungen", "beta", "Änderungen"]) {
    await nameInput.fill(name);
    await page.getByLabel("Zielordner").selectOption({ label: "Haus" });
    await page.getByLabel("Wert für Bedingung 1").fill("chef@example.com");
    await page.getByRole("button", { name: "Regel speichern" }).click();
    await expect(rows.getByText(name, { exact: true })).toBeVisible();
  }

  await expect(rows).toHaveText(["Änderungen", "beta", "Zahlungen"]);

  await page.getByRole("button", { name: "Aktionen für Zahlungen" }).click();
  await page.getByRole("menuitem", { name: "Bearbeiten" }).click();
  await nameInput.fill("Abos");
  await page.getByRole("button", { name: "Regel aktualisieren" }).click();
  await expect(rows).toHaveText(["Abos", "Änderungen", "beta"]);
});

test("creates, toggles, edits and removes folder rules", async ({ page }) => {
  await page.goto("/");
  const folderManagement = page.getByRole("button", { name: "Ordner", exact: true });
  await expect(folderManagement.locator("+ button")).toHaveText("Regeln");
  await expect(folderManagement.locator("+ button + button")).toHaveText("Konten");
  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  await expect(page.getByText("Noch keine Regeln angelegt.")).toBeVisible();
  await expect(page.getByRole("button", { name: /Zur Nachrichtenliste/ })).toHaveCount(0);

  await page.getByRole("textbox", { name: "Regelname" }).fill("Chef-Mails");
  await page.getByLabel("Zielordner").selectOption({ label: "Haus" });
  await page.getByLabel("Konto").selectOption({ label: "Privat" });
  await page.getByLabel("Wert für Bedingung 1").fill("chef@example.com");
  await page.getByRole("button", { name: "Regel speichern" }).click();

  const table = page.getByRole("table", { name: "Regeln verwalten" });
  await expect(table.getByRole("columnheader")).toHaveText([
    "Name",
    "Status",
    "Bedingungen",
    "Zielordner",
    "Konto",
    "Als gelesen markieren",
    "Aktionen"
  ]);
  const rule = table.getByRole("row").filter({ has: page.getByRole("rowheader", { name: "Chef-Mails" }) });
  await expect(rule.getByRole("cell")).toHaveText([
    "Aktiv",
    "Absender Adresse oder Domain: chef@example.com",
    "Haus",
    "Privat",
    "Nein",
    "Aktionen"
  ]);
  await expect(page.getByRole("textbox", { name: "Regelname" })).toHaveValue("");
  await expect(rule.getByRole("checkbox")).toHaveCount(0);
  await expect(rule.getByRole("button")).toHaveCount(1);

  const trigger = rule.getByRole("button", { name: "Aktionen für Chef-Mails" });
  const menu = page.getByRole("menu", { name: "Aktionen für Chef-Mails" });
  const deactivate = menu.getByRole("menuitem", { name: "Deaktivieren", exact: true });
  await rule.getByText("Chef-Mails", { exact: true }).click();
  await expect(menu).toBeHidden();
  await rule.getByText("Chef-Mails", { exact: true }).click({ button: "right" });
  await expect(menu).toBeHidden();

  await trigger.click();
  await expect(menu).toBeVisible();
  await expect(trigger).toHaveAttribute("aria-expanded", "true");
  const buttonBounds = (await trigger.boundingBox())!;
  const menuBounds = (await menu.boundingBox())!;
  expect(menuBounds.y).toBeGreaterThanOrEqual(buttonBounds.y + buttonBounds.height);
  expect(Math.abs(menuBounds.x + menuBounds.width - buttonBounds.x - buttonBounds.width)).toBeLessThan(2);
  await trigger.click();
  await expect(menu).toBeHidden();
  await expect(trigger).toHaveAttribute("aria-expanded", "false");

  await trigger.press("Enter");
  await expect(deactivate).toBeFocused();
  await deactivate.press("Escape");
  await expect(menu).toBeHidden();
  await expect(trigger).toBeFocused();

  await trigger.click();
  await deactivate.click();
  await expect(rule).toContainText("Deaktiviert");
  await trigger.press("Space");
  const activate = menu.getByRole("menuitem", { name: "Aktivieren", exact: true });
  await expect(activate).toBeFocused();
  await activate.click();
  await expect(rule.getByRole("cell", { name: "Aktiv", exact: true })).toBeVisible();

  await trigger.click();
  await menu.getByRole("menuitem", { name: "Bearbeiten" }).click();
  await expect(page.getByLabel("Zielordner")).toHaveValue("1");
  await page.getByLabel("Wert für Bedingung 1").fill("team@example.com");
  await page.getByRole("button", { name: "Regel aktualisieren" }).click();
  await expect(rule).toContainText("team@example.com");
  let deleteRequests = 0;
  page.on("request", (request) => {
    if (request.method() === "DELETE" && new URL(request.url()).pathname === "/api/rules/1") deleteRequests++;
  });
  await trigger.click();
  await menu.getByRole("menuitem", { name: "Löschen" }).click();
  const confirmation = page.locator(".managed-rule-detail");
  await expect(confirmation).toContainText("Regel „Chef-Mails“ löschen?");
  await expect(page.locator(".managed-rule")).toHaveCount(1);
  expect(deleteRequests).toBe(0);
  await confirmation.getByRole("button", { name: "Abbrechen" }).click();
  await expect(confirmation).toHaveCount(0);

  await trigger.click();
  await menu.getByRole("menuitem", { name: "Löschen" }).click();
  await page.getByRole("button", { name: "Regel löschen", exact: true }).click();
  await expect(page.locator(".managed-rule")).toHaveCount(0);
  expect(deleteRequests).toBe(1);
  await page.setViewportSize({ width: 390, height: 840 });
  await page.getByRole("button", { name: "Ordner anzeigen" }).click();
  await folder(page, "Inbox").click();
  await expect(page.getByRole("table", { name: "Nachrichten" })).toBeVisible();
});

test("runs a trash rule from its dropdown and refreshes the mailbox counts", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  await page.getByRole("textbox", { name: "Regelname" }).fill("Markt in den Papierkorb");
  await page.getByLabel("Zielordner").selectOption({ label: "Papierkorb" });
  await page.getByLabel("Feld für Bedingung 1").selectOption("subject");
  await page.getByLabel("Wert für Bedingung 1").fill("Markt");
  await page.getByRole("button", { name: "Regel speichern" }).click();

  const rule = page.locator(".managed-rule");
  await expect(rule.getByRole("cell", { name: "Papierkorb", exact: true })).toBeVisible();
  const trigger = rule.getByRole("button", { name: "Aktionen für Markt in den Papierkorb" });
  await trigger.click();
  await page.getByRole("menuitem", { name: "Ausführen", exact: true }).click();
  await expect(page.getByRole("status")).toHaveText("Regel ausgeführt. 1 Mail geändert.");
  await expect(folder(page, "Papierkorb").locator(".folder-count")).toHaveText("1 / 1");
  await expect(folder(page, "Ebay").locator(".folder-count")).toHaveText("0 / 0");

  await trigger.click();
  await page.getByRole("menuitem", { name: "Ausführen", exact: true }).click();
  await expect(page.getByRole("status")).toHaveText("Regel ausgeführt. Keine Mail geändert.");
  await folder(page, "Papierkorb").click();
  await expect(page.getByRole("row", { name: /Garten Markt/ })).toBeVisible();
});

test("saves, edits and runs a rule that marks mail as read without a target folder", async ({ page }) => {
  await page.goto("/");
  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  await page.getByRole("textbox", { name: "Regelname" }).fill("Markt als gelesen");
  await page.getByLabel("Feld für Bedingung 1").selectOption("subject");
  await page.getByLabel("Wert für Bedingung 1").fill("Markt");
  const markAsRead = page.getByRole("checkbox", { name: "Als gelesen markieren" });
  await markAsRead.check();
  await page.getByRole("button", { name: "Regel speichern" }).click();

  const rule = page.locator(".managed-rule");
  await expect(rule.getByRole("cell", { name: "Ja", exact: true })).toBeVisible();
  const trigger = rule.getByRole("button", { name: "Aktionen für Markt als gelesen" });
  await trigger.click();
  await page.getByRole("menuitem", { name: "Bearbeiten", exact: true }).click();
  await expect(markAsRead).toBeChecked();
  await expect(page.getByLabel("Zielordner")).toHaveValue("");
  await page.getByRole("button", { name: "Abbrechen" }).click();

  await trigger.click();
  await page.getByRole("menuitem", { name: "Ausführen", exact: true }).click();
  await expect(page.getByRole("status")).toHaveText("Regel ausgeführt. 1 Mail geändert.");
  await expect(folder(page, "Ebay").locator(".folder-count")).toHaveText("0 / 1");
  await folder(page, "Ebay").click();
  await expect(page.getByRole("button", { name: "Garten Markt" })).not.toHaveAttribute("data-unread");
});

test("persists the sidebar order and keeps counts beside the folder names", async ({ page }) => {
  await page.goto("/");
  const names = page.locator(".folder-row .folder-name");
  await expect(names).toHaveText(["Inbox", "Haus", "Ebay", "Gesendet"]);
  const countGap = await folder(page, "Haus").evaluate((button) => {
    const name = button.querySelector(".folder-name")!.getBoundingClientRect();
    const count = button.querySelector(".folder-count")!.getBoundingClientRect();
    return count.left - name.right;
  });
  expect(countGap).toBeLessThan(14);

  const ebayGrip = page.getByRole("button", { name: "Ebay verschieben" });
  await ebayGrip.dragTo(folder(page, "Haus"), { targetPosition: { x: 16, y: 3 } });
  await expect(names).toHaveText(["Inbox", "Ebay", "Haus", "Gesendet"]);
  await page.reload();
  await expect(names).toHaveText(["Inbox", "Ebay", "Haus", "Gesendet"]);
  await ebayGrip.press("ArrowDown");
  await expect(names).toHaveText(["Inbox", "Haus", "Ebay", "Gesendet"]);
});

test("wraps folder names at word boundaries and closes the gap to the message list", async ({ page }) => {
  const name = "IT Berichterstattungsverantwortliche";
  await page.setViewportSize({ width: 1280, height: 850 });
  await page.goto("/");
  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await page.getByRole("textbox", { name: "Neuer Ordner" }).fill(name);
  await page.getByRole("button", { name: "Anlegen" }).click();
  const longFolder = folder(page, name);
  await expect(longFolder).toBeVisible();
  await folder(page, "Inbox").click();
  await expect(page.getByRole("table", { name: "Nachrichten" })).toBeVisible();

  const linesForLongWord = await longFolder.locator(".folder-name").evaluate((element) => {
    const text = Array.from(element.childNodes).find((node) => node.nodeType === Node.TEXT_NODE)!;
    const longWord = document.createRange();
    longWord.setStart(text, "IT ".length);
    longWord.setEnd(text, text.textContent!.length);
    return new Set(Array.from(longWord.getClientRects(), (rect) => rect.top)).size;
  });
  expect(linesForLongWord).toBe(1);
  await expect(longFolder).toHaveAttribute("title", name);
  await expect(longFolder.locator(".folder-count")).toHaveCSS("color", "rgb(173, 184, 179)");

  const gap = await page.getByRole("button", { name: "Inbox verschieben" }).evaluate((grip) => {
    const list = document.querySelector(".list-card")!.getBoundingClientRect();
    return list.left - grip.getBoundingClientRect().right;
  });
  expect(gap).toBe(8);
});

test("dissolves a folder into another folder through the context menu", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await page.getByRole("button", { name: "Aktionen für Haus" }).click();
  await page.getByRole("menuitem", { name: "Auflösen" }).click();
  const target = page.getByRole("combobox", { name: "Ziel" });
  await expect(target.locator("option:not([hidden])")).toHaveText(["Inbox", "Ebay", "Gesendet", "Papierkorb"]);
  await expect(target.locator("hr + option")).toHaveText("Papierkorb");
  await expect(target).toHaveValue("");
  await expect(target).toHaveJSProperty("required", true);
  await target.selectOption({ label: "Ebay" });
  await page.getByRole("button", { name: "Ordner auflösen", exact: true }).click();
  await expect(folder(page, "Haus")).toHaveCount(0);
  await expect(page).toHaveURL(/[?&]folderId=2(?:&|$)/);
  await folder(page, "Ebay").click();
  await expect(folder(page, "Ebay")).toHaveAttribute("aria-pressed", "true");
  await expect(page.locator("tbody tr")).toHaveCount(3);
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /Garten Markt/ })).toBeVisible();
});

test("offers the trash as a destination for the last user folder", async ({ page }) => {
  await page.goto("/");
  await folder(page, "Haus").click();
  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await page.getByRole("button", { name: "Aktionen für Ebay" }).click();
  await page.getByRole("menuitem", { name: "Entfernen" }).click();
  await page.getByRole("button", { name: "Ordner entfernen", exact: true }).click();
  await expect(folder(page, "Ebay")).toHaveCount(0);

  await page.getByRole("button", { name: "Aktionen für Haus" }).click();
  const dissolve = page.getByRole("menuitem", { name: "Auflösen" });
  await expect(dissolve).toBeEnabled();
  await dissolve.click();
  await page.getByRole("combobox", { name: "Ziel" }).selectOption({ label: "Papierkorb" });
  await page.getByRole("button", { name: "Ordner auflösen", exact: true }).click();

  await expect(folder(page, "Haus")).toHaveCount(0);
  await expect(page).toHaveURL(/[?&]folderId=4(?:&|$)/);
  await folder(page, "Papierkorb").click();
  await expect(folder(page, "Papierkorb")).toHaveAttribute("aria-pressed", "true");
  await expect(page.locator("tbody tr")).toHaveCount(2);
  await expect(page.getByRole("row", { name: /Garten Plan/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /Regal/ })).toBeVisible();
  await expect(page.getByRole("row", { name: /Garten Markt/ })).toHaveCount(0);
});

test("sorts the message list by size in both directions and keeps the order on reload", async ({ page }) => {
  await page.goto("/?folder=Haus");
  const sortBySize = page.getByRole("button", { name: "Größe", exact: true });
  const sizes = page.locator("tbody tr td.message-size");
  const header = page.getByRole("columnheader", { name: "Größe", exact: true });

  await sortBySize.click();
  await expect(header).toHaveAttribute("aria-sort", "ascending");
  await expect(sizes).toHaveText(["800 B", "2,4 kB"]);

  await sortBySize.click();
  await expect(header).toHaveAttribute("aria-sort", "descending");
  await expect(sizes).toHaveText(["2,4 kB", "800 B"]);

  await page.reload();
  await expect(header).toHaveAttribute("aria-sort", "descending");
  await expect(sizes).toHaveText(["2,4 kB", "800 B"]);
});

test("has no automatically detectable accessibility violations in main views", async ({ page }) => {
  const checkAccessibility = async () => {
    const results = await new AxeBuilder({ page }).withTags(["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"]).analyze();
    expect(results.violations).toEqual([]);
  };

  await page.goto("/?folder=Haus");
  await checkAccessibility();
  await page.getByRole("button", { name: /Garten Plan/ }).click();
  await expect(page.getByRole("heading", { name: "Garten Plan", exact: true })).toBeVisible();
  await checkAccessibility();
  await page.getByRole("button", { name: "Zur Nachrichtenliste", exact: true }).click();

  await page.getByRole("button", { name: "Ordner", exact: true }).click();
  await checkAccessibility();
  await page.getByRole("button", { name: "Regeln", exact: true }).click();
  await checkAccessibility();
  await page.getByRole("button", { name: "Konten", exact: true }).click();
  await checkAccessibility();

  await page.getByRole("button", { name: "Neue E-Mail schreiben" }).click();
  await expect(page.getByRole("heading", { name: "Neue E-Mail" })).toBeVisible();
  await checkAccessibility();
});
