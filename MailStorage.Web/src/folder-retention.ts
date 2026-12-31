export const MAX_RETENTION_DAYS = 36500;

export function parseRetentionDays(value: string): number | null | undefined {
  const trimmed = value.trim();
  if (!trimmed) return null;
  const days = Number(trimmed);
  if (!Number.isInteger(days) || days < 1 || days > MAX_RETENTION_DAYS) return undefined;
  return days;
}

export function formatRetentionDays(days: number | null | undefined): string {
  return days == null ? "" : String(days);
}

export function describeRetentionDays(days: number | null | undefined): string {
  return days == null ? "keine" : `${days} Tage`;
}
