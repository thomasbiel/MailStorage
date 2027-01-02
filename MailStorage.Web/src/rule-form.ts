import type { MailRule, MailRuleInput, MessageRuleSource, RuleCondition, RuleField, RuleOperator } from "./archive-api";

export const MAX_RULE_CONDITION_LENGTH = 500;
export const MAX_RULE_CONDITIONS = 20;

export interface RuleDraft {
  id?: number;
  name: string;
  targetFolderId: number | null;
  markAsRead: boolean;
  accountId: number | null;
  isEnabled: boolean;
  conditions: RuleCondition[];
}

export const RULE_FIELD_LABELS: Record<RuleField, string> = {
  sender: "Absender",
  recipient: "Empfänger",
  subject: "Betreff",
  body: "Mailtext"
};

export const RULE_OPERATOR_LABELS: Record<RuleOperator, string> = {
  addressOrDomain: "Adresse oder Domain",
  contains: "enthält",
  startsWith: "beginnt mit"
};

export const RULE_OPERATORS: Record<RuleField, readonly RuleOperator[]> = {
  sender: ["addressOrDomain"],
  recipient: ["addressOrDomain"],
  subject: ["contains", "startsWith"],
  body: ["contains", "startsWith"]
};

export function defaultOperator(field: RuleField): RuleOperator {
  return RULE_OPERATORS[field][0];
}

export function isValidOperator(field: RuleField, operator: RuleOperator): boolean {
  return RULE_OPERATORS[field].includes(operator);
}

export function newRuleCondition(field: RuleField = "sender"): RuleCondition {
  return { field, operator: defaultOperator(field), value: "" };
}

export function sourceSuggestions(source: MessageRuleSource): RuleCondition[] {
  return [
    ...source.senderAddresses.map((value) => ({ ...newRuleCondition("sender"), value })),
    ...source.recipientAddresses.map((value) => ({ ...newRuleCondition("recipient"), value })),
    { ...newRuleCondition("subject"), value: source.subject.trim().slice(0, MAX_RULE_CONDITION_LENGTH) }
  ].filter((condition) => condition.value);
}

export function emptyRuleDraft(): RuleDraft {
  return {
    name: "",
    targetFolderId: null,
    markAsRead: false,
    accountId: null,
    isEnabled: true,
    conditions: [newRuleCondition()]
  };
}

export function ruleToDraft(rule: MailRule): RuleDraft {
  return {
    id: rule.id,
    name: rule.name,
    targetFolderId: rule.targetFolderId,
    markAsRead: rule.markAsRead,
    accountId: rule.accountId,
    isEnabled: rule.isEnabled,
    conditions: rule.conditions.map((condition) => ({ ...condition }))
  };
}

export function draftToInput(draft: RuleDraft): MailRuleInput | null {
  if (draft.targetFolderId === null && !draft.markAsRead) return null;
  return {
    name: draft.name,
    targetFolderId: draft.targetFolderId,
    markAsRead: draft.markAsRead,
    accountId: draft.accountId,
    isEnabled: draft.isEnabled,
    conditions: draft.conditions.map((condition) => ({ ...condition }))
  };
}

export function ruleToInput(rule: MailRule): MailRuleInput {
  return {
    name: rule.name,
    targetFolderId: rule.targetFolderId,
    markAsRead: rule.markAsRead,
    accountId: rule.accountId,
    isEnabled: rule.isEnabled,
    conditions: rule.conditions.map((condition) => ({ ...condition }))
  };
}

export function describeCondition(condition: RuleCondition): string {
  return `${RULE_FIELD_LABELS[condition.field]} ${RULE_OPERATOR_LABELS[condition.operator]}: ${condition.value}`;
}
