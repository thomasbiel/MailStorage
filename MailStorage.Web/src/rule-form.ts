import type { FlagRule, FlagRuleInput, RuleCondition, RuleField, RuleOperator } from "./archive-api";

export interface RuleDraft {
  id?: number;
  name: string;
  targetFlagId: number | null;
  targetTrash: boolean;
  markAsRead: boolean;
  accountId: number | null;
  isEnabled: boolean;
  conditions: RuleCondition[];
}

export const RULE_FIELD_LABELS: Record<RuleField, string> = {
  sender: "Absender",
  recipient: "Empfänger",
  subject: "Betreff"
};

export const RULE_OPERATOR_LABELS: Record<RuleOperator, string> = {
  addressOrDomain: "Adresse oder Domain",
  contains: "enthält",
  startsWith: "beginnt mit"
};

export const RULE_OPERATORS: Record<RuleField, readonly RuleOperator[]> = {
  sender: ["addressOrDomain"],
  recipient: ["addressOrDomain"],
  subject: ["contains", "startsWith"]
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

export function emptyRuleDraft(): RuleDraft {
  return {
    name: "",
    targetFlagId: null,
    targetTrash: false,
    markAsRead: false,
    accountId: null,
    isEnabled: true,
    conditions: [newRuleCondition()]
  };
}

export function ruleToDraft(rule: FlagRule): RuleDraft {
  return {
    id: rule.id,
    name: rule.name,
    targetFlagId: rule.targetFlagId,
    targetTrash: rule.targetTrash,
    markAsRead: rule.markAsRead,
    accountId: rule.accountId,
    isEnabled: rule.isEnabled,
    conditions: rule.conditions.map(condition => ({ ...condition }))
  };
}

export function draftToInput(draft: RuleDraft): FlagRuleInput | null {
  if (draft.targetFlagId === null && !draft.targetTrash && !draft.markAsRead) return null;
  return {
    name: draft.name,
    targetFlagId: draft.targetFlagId,
    ...(draft.targetTrash ? { targetTrash: true } : {}),
    markAsRead: draft.markAsRead,
    accountId: draft.accountId,
    isEnabled: draft.isEnabled,
    conditions: draft.conditions.map(condition => ({ ...condition }))
  };
}

export function ruleToInput(rule: FlagRule): FlagRuleInput {
  return {
    name: rule.name,
    targetFlagId: rule.targetFlagId,
    ...(rule.targetTrash ? { targetTrash: true } : {}),
    markAsRead: rule.markAsRead,
    accountId: rule.accountId,
    isEnabled: rule.isEnabled,
    conditions: rule.conditions.map(condition => ({ ...condition }))
  };
}

export function describeCondition(condition: RuleCondition): string {
  return `${RULE_FIELD_LABELS[condition.field]} ${RULE_OPERATOR_LABELS[condition.operator]}: ${condition.value}`;
}
