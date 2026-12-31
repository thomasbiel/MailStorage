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

async function getJson<T>(url: string, signal?: AbortSignal): Promise<T> {
  const response = await fetch(url, { signal });
  if (!response.ok) {
    throw new Error(`HTTP ${response.status}`);
  }
  return response.json() as Promise<T>;
}

async function changeFolder(method: string, id?: number, name?: string) {
  const response = await fetch(id === undefined ? "/api/folders" : `/api/folders/${id}`, {
    method,
    headers: name === undefined ? undefined : { "Content-Type": "application/json" },
    body: name === undefined ? undefined : JSON.stringify({ name })
  });

  if (response.status === 409) {
    throw new Error("Einen Ordner mit diesem Namen gibt es bereits.");
  }
  if (response.status === 400) {
    throw new Error("Dieser Ordnername ist leer, ungültig oder reserviert.");
  }
  if (!response.ok) {
    throw new Error("Der Ordner konnte nicht gespeichert werden.");
  }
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
    const response = await fetch("/api/folders/order", {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ ids })
    });
    if (response.status === 409) {
      throw new Error("Die Ordner haben sich inzwischen geändert. Bitte versuche es erneut.");
    }
    if (!response.ok) {
      throw new Error("Die Reihenfolge konnte nicht gespeichert werden.");
    }
  },
  async dissolveFolder(id: number, targetId: number) {
    const response = await fetch(`/api/folders/${id}/dissolve`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ targetId })
    });
    if (!response.ok) {
      throw new Error("Der Ordner konnte nicht aufgelöst werden.");
    }
  },
  async saveFolderRetention(id: number, retentionDays: number | null) {
    const response = await fetch(`/api/folders/${id}/retention`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ retentionDays })
    });
    if (response.status === 400) {
      throw new Error("Die Altersgrenze muss eine positive Anzahl Tage sein.");
    }
    if (!response.ok) {
      throw new Error("Die Altersgrenze konnte nicht gespeichert werden.");
    }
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
    const response = await fetch(`/api/messages/${id}/read`, { method: isRead ? "PUT" : "DELETE" });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
  },
  async setMessagesRead(messageIds: readonly number[], isRead: boolean) {
    const response = await fetch("/api/messages/read", {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ messageIds, isRead })
    });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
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
    const response = await fetch(`/api/messages/${id}/trash`, { method: "PUT" });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
  },
  async moveToFolder(id: number, folderId: number) {
    const response = await fetch(`/api/messages/${id}/folder`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ folderId })
    });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
  },
  async moveMessages(messageIds: readonly number[], folderId: number) {
    const response = await fetch("/api/messages/folder", {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ messageIds, folderId })
    });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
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
    const response = await fetch(`/api/accounts/${id}`, { method: "DELETE" });
    if (!response.ok) {
      throw new Error("Das Konto konnte nicht gelöscht werden.");
    }
  },
  async testAccount(id: number): Promise<AccountTestResult> {
    const response = await fetch(`/api/accounts/${id}/test`, { method: "POST" });
    if (!response.ok) {
      throw new Error("Das Konto konnte nicht getestet werden.");
    }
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
    const response = await fetch(`/api/rules/${id}/execute`, {
      method: "POST",
      headers: { "Content-Type": "application/json" }
    });
    if (!response.ok) throw new Error("Die Regel konnte nicht ausgeführt werden.");

    const result = await response.json() as { appliedCount: number };
    return result.appliedCount;
  },
  async deleteRule(id: number) {
    const response = await fetch(`/api/rules/${id}`, { method: "DELETE" });
    if (!response.ok) {
      throw new Error("Die Regel konnte nicht gelöscht werden.");
    }
  }
};

async function saveAccount(method: string, id: number | undefined, input: ArchiveAccountInput) {
  const response = await fetch(id === undefined ? "/api/accounts" : `/api/accounts/${id}`, {
    method,
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(input)
  });
  if (response.status === 409) {
    throw new Error("Ein Konto mit diesen POP3-Zugangsdaten gibt es bereits.");
  }
  if (response.status === 400) {
    throw new Error("Die Kontodaten sind ungültig. Prüfe Server, Ports und Zugangsdaten.");
  }
  if (!response.ok) {
    throw new Error("Das Konto konnte nicht gespeichert werden.");
  }
}

async function sendCompose(url: string, input: ComposeInput) {
  const response = await fetch(url, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(input)
  });
  if (!response.ok) {
    const problem = await response.json().catch(() => undefined) as { detail?: string } | undefined;
    throw new Error(problem?.detail ?? "Die Mail konnte nicht gesendet werden.");
  }
}

async function saveRule(method: string, id: number | undefined, input: MailRuleInput) {
  const response = await fetch(id === undefined ? "/api/rules" : `/api/rules/${id}`, {
    method,
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(input)
  });
  if (response.status === 404) {
    throw new Error("Die Regel wurde nicht gefunden.");
  }
  if (response.status === 400) {
    throw new Error("Die Regel ist ungültig. Prüfe die Bedingungen und Aktionen.");
  }
  if (!response.ok) {
    throw new Error("Die Regel konnte nicht gespeichert werden.");
  }
}
