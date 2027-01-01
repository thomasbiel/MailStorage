const formatNumber = new Intl.NumberFormat("de-DE", { maximumFractionDigits: 1 });
const units = ["B", "kB", "MB", "GB"];
const ONE_MEGABYTE_BYTES = 1_000_000;

export function formatMailSize(bytes: number | null | undefined): string {
  if (bytes == null) {
    return "-";
  }

  let value = bytes;
  let unit = 0;
  while (value >= 1000 && unit < units.length - 1) {
    value /= 1000;
    unit++;
  }
  return `${formatNumber.format(value)} ${units[unit]}`;
}

export function isLargeMailSize(bytes: number | null | undefined): boolean {
  return bytes != null && bytes >= ONE_MEGABYTE_BYTES;
}
