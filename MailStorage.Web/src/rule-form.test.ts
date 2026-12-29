import { describe, expect, it } from "vitest";
import type { FlagRule } from "./archive-api";
import {
  defaultOperator,
  describeCondition,
  draftToInput,
  emptyRuleDraft,
  isValidOperator,
  newRuleCondition,
  ruleToDraft,
  ruleToInput
} from "./rule-form";

const rule: FlagRule = {
  id: 7,
  name: "Chef-Mails",
  accountId: 2,
  targetFlagId: 3,
  targetFlagName: "Haus",
  targetTrash: false,
  markAsRead: false,
  isEnabled: true,
  conditions: [
    { field: "sender", operator: "addressOrDomain", value: "chef@example.com" },
    { field: "subject", operator: "contains", value: "Rechnung" }
  ]
};

describe("rule form", () => {
  it("round trips a rule through an editable draft and API input", () => {
    const draft = ruleToDraft(rule);
    expect(draft).toEqual({
      id: 7,
      name: "Chef-Mails",
      accountId: 2,
      targetFlagId: 3,
      targetTrash: false,
      markAsRead: false,
      isEnabled: true,
      conditions: rule.conditions
    });
    expect(draftToInput(draft)).toEqual({
      name: "Chef-Mails",
      accountId: 2,
      targetFlagId: 3,
      markAsRead: false,
      isEnabled: true,
      conditions: rule.conditions
    });
    expect(ruleToInput(rule)).toEqual(draftToInput(draft));
  });

  it("requires an action before creating API input", () => {
    const draft = emptyRuleDraft();
    expect(draft.targetFlagId).toBeNull();
    expect(draftToInput(draft)).toBeNull();
    expect(draftToInput({ ...draft, targetFlagId: 4 })?.targetFlagId).toBe(4);
    expect(draftToInput({ ...draft, markAsRead: true })).toMatchObject({ targetFlagId: null, markAsRead: true });
  });

  it("round trips the trash target as an explicit action", () => {
    const trashRule = { ...rule, targetFlagId: null, targetFlagName: "Papierkorb", targetTrash: true };
    const draft = ruleToDraft(trashRule);
    expect(draft.targetTrash).toBe(true);
    expect(draftToInput(draft)).toMatchObject({ targetFlagId: null, targetTrash: true });
    expect(ruleToInput(trashRule)).toEqual(draftToInput(draft));
  });

  it("defaults the operator to one valid for the field", () => {
    expect(defaultOperator("sender")).toBe("addressOrDomain");
    expect(defaultOperator("recipient")).toBe("addressOrDomain");
    expect(defaultOperator("subject")).toBe("contains");
    expect(isValidOperator("subject", "startsWith")).toBe(true);
    expect(isValidOperator("sender", "contains")).toBe(false);
    expect(newRuleCondition("subject")).toEqual({ field: "subject", operator: "contains", value: "" });
  });

  it("describes conditions for the rule list", () => {
    expect(describeCondition(rule.conditions[0])).toBe("Absender Adresse oder Domain: chef@example.com");
    expect(describeCondition(rule.conditions[1])).toBe("Betreff enthält: Rechnung");
  });
});
