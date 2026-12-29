import { isArabic, regionalDate, regionalDateFormatter, regionalMoney, regionalNumber } from "./regional"

export const formatCurrency = regionalMoney
export function formatNumber(value: number, locale?: string) {
  return regionalNumber(value, locale)
}

function render(iso: string | null | undefined, format: (value: Date) => string) {
  if (!iso) return "—"
  const value = new Date(iso)
  return Number.isFinite(value.getTime()) ? format(value) : iso
}

export function formatDate(iso?: string | null, locale?: string) {
  return render(iso, value => regionalDate(value, locale))
}

export function formatTime(iso?: string | null, locale?: string) {
  return render(iso, value => regionalDateFormatter(locale, { timeStyle: "medium" }).format(value))
}

export function formatDateTime(iso?: string | null, locale?: string) {
  return render(iso, value => isArabic(locale)
    ? regionalDate(value, locale) + " · " + formatTime(iso, locale)
    : regionalDateFormatter(locale, { dateStyle: "short", timeStyle: "medium" }).format(value))
}
