import { writeArchiveState, type ArchiveState } from "./archive-state";

export interface ArchiveFlag {
  name: string;
  count: number;
  unreadCount: number;
  isTrash: boolean;
  id: number | null;
}

export interface ArchiveMessage {
  id: number;
  subject: string;
  sender: string;
  receivedAt: string | null;
  isRead: boolean;
  sizeBytes: number | null;
}

export interface ArchiveMessageDetail {
  message: ArchiveMessage;
  recipients: string;
  body: string;
  flags: string[];
  isTrashed: boolean;
  attachments: ArchiveAttachment[];
  attachmentsPending: boolean;
  fileTypeIconsAvailable: boolean;
}

export interface ArchiveAttachment {
  id: number;
  name: string;
}

export type ComposeMode = "reply" | "forward";
export interface ComposeInput { to: string; subject: string; body: string; }
export interface ComposeDraft extends ComposeInput {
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
  accountType: string;
  lastFetchAt: string | null;
  lastFetchStatus: string | null;
}

export type RuleField = "sender" | "recipient" | "subject";
export type RuleOperator = "addressOrDomain" | "contains" | "startsWith";

export interface RuleCondition {
  field: RuleField;
  operator: RuleOperator;
  value: string;
}

export interface FlagRule {
  id: number;
  name: string;
  accountId: number | null;
  targetFlagId: number | null;
  targetFlagName: string | null;
  targetTrash: boolean;
  markAsRead: boolean;
  isEnabled: boolean;
  conditions: RuleCondition[];
}

export interface FlagRuleInput {
  name: string;
  accountId: number | null;
  targetFlagId: number | null;
  targetTrash?: boolean;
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

async function changeFlag(method: string, id?: number, name?: string) {
  const response = await fetch(id === undefined ? "/api/flags" : `/api/flags/${id}`, {
    method,
    headers: name === undefined ? undefined : { "Content-Type": "application/json" },
    body: name === undefined ? undefined : JSON.stringify({ name })
  });

  if (response.status === 409) {
    throw new Error("Ein Flag mit diesem Namen gibt es bereits.");
  }
  if (response.status === 400) {
    throw new Error("Dieser Flag-Name ist leer, ungültig oder reserviert.");
  }
  if (!response.ok) {
    throw new Error("Das Flag konnte nicht gespeichert werden.");
  }
}

export const archiveApi = {
  flags(signal?: AbortSignal) {
    return getJson<ArchiveFlag[]>("/api/flags", signal);
  },
  createFlag(name: string) {
    return changeFlag("POST", undefined, name);
  },
  renameFlag(id: number, name: string) {
    return changeFlag("PUT", id, name);
  },
  deleteFlag(id: number) {
    return changeFlag("DELETE", id);
  },
  async saveFlagOrder(ids: readonly number[]) {
    const response = await fetch("/api/flags/order", {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ ids })
    });
    if (response.status === 409) {
      throw new Error("Die Flags haben sich inzwischen geändert. Bitte versuche es erneut.");
    }
    if (!response.ok) {
      throw new Error("Die Reihenfolge konnte nicht gespeichert werden.");
    }
  },
  async dissolveFlag(id: number, targetId: number | null) {
    const response = await fetch(`/api/flags/${id}/dissolve`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(targetId === null ? { trash: true } : { targetId })
    });
    if (!response.ok) {
      throw new Error("Das Flag konnte nicht aufgelöst werden.");
    }
  },
  messages(state: ArchiveState, signal: AbortSignal) {
    return getJson<ArchivePage>(`/api/messages?${writeArchiveState(state)}`, signal);
  },
  message(id: number, signal: AbortSignal) {
    return getJson<ArchiveMessageDetail>(`/api/messages/${id}`, signal);
  },
  async setRead(id: number, isRead: boolean) {
    const response = await fetch(`/api/messages/${id}/read`, { method: isRead ? "PUT" : "DELETE" });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
  },
  composeDraft(id: number, mode: ComposeMode, signal: AbortSignal) {
    return getJson<ComposeDraft>(`/api/messages/${id}/compose/${mode}`, signal);
  },
  async sendMessage(id: number, mode: ComposeMode, input: ComposeInput) {
    const response = await fetch(`/api/messages/${id}/compose/${mode}`, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(input)
    });
    if (!response.ok) {
      const problem = await response.json().catch(() => undefined) as { detail?: string } | undefined;
      throw new Error(problem?.detail ?? "Die Mail konnte nicht gesendet werden.");
    }
  },
  async moveToTrash(id: number) {
    const response = await fetch(`/api/messages/${id}/trash`, { method: "PUT" });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
  },
  async assignFlag(id: number, flag: string) {
    const response = await fetch(`/api/messages/${id}/flags`, {
      method: "PUT",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ flag })
    });
    if (!response.ok) {
      throw new Error(`HTTP ${response.status}`);
    }
  },
  accounts(signal?: AbortSignal) {
    return getJson<ArchiveAccount[]>("/api/accounts", signal);
  },
  rules(signal?: AbortSignal) {
    return getJson<FlagRule[]>("/api/rules", signal);
  },
  createRule(input: FlagRuleInput) {
    return saveRule("POST", undefined, input);
  },
  updateRule(id: number, input: FlagRuleInput) {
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

async function saveRule(method: string, id: number | undefined, input: FlagRuleInput) {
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
