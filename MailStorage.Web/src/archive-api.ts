import { writeArchiveState, type ArchiveState, type FolderType } from "./archive-state";

export interface ArchiveFolder {
  name: string;
  count: number;
  unreadCount: number;
  type: FolderType;
  id: number;
  retentionDays: number | null;
}

export interface ArchiveMessage {
  id: number;
  subject: string;
  sender: string;
  receivedAt: string | null;
  isRead: boolean;
  sizeBytes: number | null;
  hasAttachments: boolean;
}

export interface ArchiveMessageDetail {
  message: ArchiveMessage;
  recipients: string;
  body: string;
  folder: string;
  folderId: number;
  folderType: FolderType;
  attachments: ArchiveAttachment[];
  attachmentsPending: boolean;
  fileTypeIconsAvailable: boolean;
}

export interface ArchiveAttachment {
  id: number;
  name: string;
}

export type ComposeMode = "reply" | "forward";
export interface ComposeAttachmentInput {
  name: string;
  contentBase64: string;
}
export interface ComposeInput {
  to: string;
  cc: string;
  bcc: string;
  subject: string;
  body: string;
  attachments: ComposeAttachmentInput[];
}
export interface ComposeDraft {
  to: string;
  cc: string;
  bcc: string;
  subject: string;
  body: string;
  attachments: ArchiveAttachment[];
  canSend: boolean;
}

export interface ArchivePage {
  messages: ArchiveMessage[];
  total: number;
  pageSize: number;
}

export interface ArchiveAccount {
  id: number;
  displayName: string;
  accountType: "pop3" | "archive" | string;
  lastFetchAt: string | null;
  lastFetchStatus: string | null;
  pop3Host: string | null;
  pop3Port: number | null;
  pop3SocketOptions: string | null;
  pop3UserName: string | null;
  pop3PollIntervalMinutes: number | null;
  pop3RetentionMonths: number | null;
  smtpHost: string | null;
  smtpPort: number | null;
  smtpSocketOptions: string | null;
}

export interface ArchiveAccountInput {
  displayName: string;
  accountType: "pop3" | "archive";
  pop3Host: string | null;
  pop3Port: number | null;
  pop3SocketOptions: string | null;
  pop3UserName: string | null;
  pop3PollIntervalMinutes: number | null;
  pop3RetentionMonths: number | null;
  smtpHost: string | null;
  smtpPort: number | null;
  smtpSocketOptions: string | null;
}

export type AccountTestStatus = "ok" | "failed" | "notConfigured";

export interface AccountTestCheck {
  status: AccountTestStatus;
  message: string | null;
}

export interface AccountTestResult {
  pop3: AccountTestCheck;
  smtp: AccountTestCheck;
}

export type RuleField = "sender" | "recipient" | "subject" | "body";
export type RuleOperator = "addressOrDomain" | "contains" | "startsWith";

export interface RuleCondition {
  field: RuleField;
  operator: RuleOperator;
  value: string;
}

export interface MessageRuleSource {
  subject: string;
  senderAddresses: string[];
  recipientAddresses: string[];
  body: string;
}

export interface MailRule {
  id: number;
  name: string;
  accountId: number | null;
  targetFolderId: number | null;
  targetFolderName: string | null;
  markAsRead: boolean;
  isEnabled: boolean;
  conditions: RuleCondition[];
}

export interface MailRuleInput {
  name: string;
  accountId: number | null;
  targetFolderId: number | null;
  markAsRead: boolean;
  isEnabled: boolean;
  conditions: RuleCondition[];
}

const REQUEST_TIMEOUT_MS = 30_000;

async function requestJson(url: string, method: string, body?: unknown, signal?: AbortSignal): Promise<Response> {
  const timeout = AbortSignal.timeout(REQUEST_TIMEOUT_MS);
  const combinedSignal = signal ? AbortSignal.any([signal, timeout]) : timeout;
  const init: RequestInit = { method, signal: combinedSignal };
  if (body !== undefined) {
    init.headers = { "Content-Type": "application/json" };
    init.body = JSON.stringify(body);
  }
  return fetch(url, init);
}

function requireOk(response: Response, message = `HTTP ${response.status}`) {
  if (!response.ok) {
    throw new Error(message);
  }
}

async function getJson<T>(url: string, signal?: AbortSignal): Promise<T> {
  const response = await requestJson(url, "GET", undefined, signal);
  requireOk(response);
  return response.json() as Promise<T>;
}

async function changeFolder(method: string, id?: number, name?: string) {
  const response = await requestJson(
    id === undefined ? "/api/folders" : `/api/folders/${id}`,
    method,
    name === undefined ? undefined : { name }
  );

  if (response.status === 409) {
    throw new Error("Einen Ordner mit diesem Namen gibt es bereits.");
  }
  if (response.status === 400) {
    throw new Error("Dieser Ordnername ist leer, ungültig oder reserviert.");
  }
  requireOk(response, "Der Ordner konnte nicht gespeichert werden.");
}

export const archiveApi = {
  folders(signal?: AbortSignal) {
    return getJson<ArchiveFolder[]>("/api/folders", signal);
  },
  createFolder(name: string) {
    return changeFolder("POST", undefined, name);
  },
  renameFolder(id: number, name: string) {
    return changeFolder("PUT", id, name);
  },
  deleteFolder(id: number) {
    return changeFolder("DELETE", id);
  },
  async saveFolderOrder(ids: readonly number[]) {
    const response = await requestJson("/api/folders/order", "PUT", { ids });
    if (response.status === 409) {
      throw new Error("Die Ordner haben sich inzwischen geändert. Bitte versuche es erneut.");
    }
    requireOk(response, "Die Reihenfolge konnte nicht gespeichert werden.");
  },
  async dissolveFolder(id: number, targetId: number) {
    const response = await requestJson(`/api/folders/${id}/dissolve`, "POST", { targetId });
    requireOk(response, "Der Ordner konnte nicht aufgelöst werden.");
  },
  async saveFolderRetention(id: number, retentionDays: number | null) {
    const response = await requestJson(`/api/folders/${id}/retention`, "PUT", { retentionDays });
    if (response.status === 400) {
      throw new Error("Die Altersgrenze muss eine positive Anzahl Tage sein.");
    }
    requireOk(response, "Die Altersgrenze konnte nicht gespeichert werden.");
  },
  messages(state: ArchiveState, limit: number, signal: AbortSignal) {
    const parameters = writeArchiveState(state);
    parameters.set("limit", String(limit));
    return getJson<ArchivePage>(`/api/messages?${parameters}`, signal);
  },
  message(id: number, signal: AbortSignal) {
    return getJson<ArchiveMessageDetail>(`/api/messages/${id}`, signal);
  },
  ruleSource(id: number, signal: AbortSignal) {
    return getJson<MessageRuleSource>(`/api/messages/${id}/rule-source`, signal);
  },
  async setRead(id: number, isRead: boolean) {
    const response = await requestJson(`/api/messages/${id}/read`, isRead ? "PUT" : "DELETE");
    requireOk(response);
  },
  async setMessagesRead(messageIds: readonly number[], isRead: boolean) {
    const response = await requestJson("/api/messages/read", "PUT", { messageIds, isRead });
    requireOk(response);
  },
  composeDraft(id: number, mode: ComposeMode, signal: AbortSignal) {
    return getJson<ComposeDraft>(`/api/messages/${id}/compose/${mode}`, signal);
  },
  composeNewDraft(signal: AbortSignal) {
    return getJson<ComposeDraft>("/api/compose/new", signal);
  },
  async sendMessage(id: number, mode: ComposeMode, input: ComposeInput) {
    await sendCompose(`/api/messages/${id}/compose/${mode}`, input);
  },
  async sendNewMessage(input: ComposeInput) {
    await sendCompose("/api/compose/new", input);
  },
  async moveToTrash(id: number) {
    const response = await requestJson(`/api/messages/${id}/trash`, "PUT");
    requireOk(response);
  },
  async moveToFolder(id: number, folderId: number) {
    const response = await requestJson(`/api/messages/${id}/folder`, "PUT", { folderId });
    requireOk(response);
  },
  async moveMessages(messageIds: readonly number[], folderId: number) {
    const response = await requestJson("/api/messages/folder", "PUT", { messageIds, folderId });
    requireOk(response);
  },
  accounts(signal?: AbortSignal) {
    return getJson<ArchiveAccount[]>("/api/accounts", signal);
  },
  createAccount(input: ArchiveAccountInput) {
    return saveAccount("POST", undefined, input);
  },
  updateAccount(id: number, input: ArchiveAccountInput) {
    return saveAccount("PUT", id, input);
  },
  async deleteAccount(id: number) {
    const response = await requestJson(`/api/accounts/${id}`, "DELETE");
    requireOk(response, "Das Konto konnte nicht gelöscht werden.");
  },
  async testAccount(id: number): Promise<AccountTestResult> {
    const response = await requestJson(`/api/accounts/${id}/test`, "POST");
    requireOk(response, "Das Konto konnte nicht getestet werden.");
    return response.json() as Promise<AccountTestResult>;
  },
  rules(signal?: AbortSignal) {
    return getJson<MailRule[]>("/api/rules", signal);
  },
  createRule(input: MailRuleInput) {
    return saveRule("POST", undefined, input);
  },
  updateRule(id: number, input: MailRuleInput) {
    return saveRule("PUT", id, input);
  },
  async executeRule(id: number): Promise<number> {
    const response = await requestJson(`/api/rules/${id}/execute`, "POST", {});
    requireOk(response, "Die Regel konnte nicht ausgeführt werden.");

    const result = (await response.json()) as { appliedCount: number };
    return result.appliedCount;
  },
  async deleteRule(id: number) {
    const response = await requestJson(`/api/rules/${id}`, "DELETE");
    requireOk(response, "Die Regel konnte nicht gelöscht werden.");
  }
};

async function saveAccount(method: string, id: number | undefined, input: ArchiveAccountInput) {
  const response = await requestJson(id === undefined ? "/api/accounts" : `/api/accounts/${id}`, method, input);
  if (response.status === 409) {
    throw new Error("Ein Konto mit diesen POP3-Zugangsdaten gibt es bereits.");
  }
  if (response.status === 400) {
    throw new Error("Die Kontodaten sind ungültig. Prüfe Server, Ports und Zugangsdaten.");
  }
  requireOk(response, "Das Konto konnte nicht gespeichert werden.");
}

async function sendCompose(url: string, input: ComposeInput) {
  const response = await requestJson(url, "POST", input);
  if (!response.ok) {
    const problem = (await response.json().catch(() => undefined)) as { detail?: string } | undefined;
    throw new Error(problem?.detail ?? "Die Mail konnte nicht gesendet werden.");
  }
}

async function saveRule(method: string, id: number | undefined, input: MailRuleInput) {
  const response = await requestJson(id === undefined ? "/api/rules" : `/api/rules/${id}`, method, input);
  if (response.status === 404) {
    throw new Error("Die Regel wurde nicht gefunden.");
  }
  if (response.status === 400) {
    throw new Error("Die Regel ist ungültig. Prüfe die Bedingungen und Aktionen.");
  }
  requireOk(response, "Die Regel konnte nicht gespeichert werden.");
}
