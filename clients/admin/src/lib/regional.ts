import i18n from "i18next"

export type RegionalSettings = {
    defaultCurrency: string;
    callingCode: string;
    timeZone: string;
    walletCurrencyAware: boolean;
};

const defaults: RegionalSettings = {
  defaultCurrency: "OMR", callingCode: "+968", timeZone: "Asia/Muscat", walletCurrencyAware: true,
}
let region = defaults

export function configureRegional(value?: Partial<RegionalSettings> | null) {
  let timeZone = defaults.timeZone
  if (value?.timeZone) {
    try {
      timeZone = new Intl.DateTimeFormat("en", { timeZone: value.timeZone }).resolvedOptions().timeZone
    } catch { /* Retain the default zone when the browser lacks this ICU entry. */ }
  }
  const currency = value?.defaultCurrency
  const code = value?.callingCode
  region = {
    timeZone,
    defaultCurrency: typeof currency === "string" && /^[A-Z]{3}$/.test(currency) ? currency : defaults.defaultCurrency,
    callingCode: typeof code === "string" && /^\+[1-9]\d{0,2}$/.test(code) ? code : defaults.callingCode,
    walletCurrencyAware: value?.walletCurrencyAware !== false,
  }
}

export const defaultCurrency = () => region.defaultCurrency
export const defaultCallingCode = () => region.callingCode
export const phonePlaceholder = () => region.callingCode + " 9123 4567"
export const canRequestTopup = (currency: string, supportsCurrencyAwareTopups = false) =>
  currency.toUpperCase() === "USD" || (region.walletCurrencyAware && supportsCurrencyAwareTopups === true)

function displayLocale(locale?: string) {
  return locale || i18n.resolvedLanguage || (typeof document !== "undefined" && document.documentElement.lang) || "en-US"
}

export const isArabic = (locale?: string) => /^ar(?:[-_]|$)/i.test(displayLocale(locale))

export function latinDigits(value: string): string {
  return value.replace(/[٠-٩۰-۹]/gu, digit => String(digit.charCodeAt(0) % 16))
}

export function normalizePhone(value?: string | null): string | undefined {
  const number = latinDigits(value ?? "").replace(/[\s().-]/gu, "").replace(/^00/, "+")
  if (!number || number === region.callingCode) return undefined
  return region.callingCode === "+968" && /^\d{8}$/.test(number) ? "+968" + number : number
}

export function validPhone(value?: string | null) {
  const number = normalizePhone(value)
  if (!number) return true
  return number.startsWith("+968") ? /^\+968\d{8}$/.test(number) : /^\+[1-9]\d{6,14}$/.test(number)
}

export function regionalNumber(value: number, locale?: string, options?: Intl.NumberFormatOptions) {
  return new Intl.NumberFormat(displayLocale(locale), { ...options, numberingSystem: "latn" }).format(value)
}

export function omrNumber(amount: number, locale?: string) {
  return regionalNumber(amount, locale, { minimumFractionDigits: 3, maximumFractionDigits: 3 })
}

export function regionalMoney(amount: number, currency: string, locale?: string) {
  const code = currency.toUpperCase()
  if (code === "OMR") return "OMR " + omrNumber(amount, locale)
  try {
    return regionalNumber(amount, locale, { style: "currency", currency: code })
  } catch {
    return code + " " + amount.toFixed(2)
  }
}

export function currencyStep(currency: string) {
  try {
    const digits = new Intl.NumberFormat("en-US", { style: "currency", currency }).resolvedOptions().maximumFractionDigits ?? 2
    return (10 ** -digits).toFixed(digits)
  } catch {
    return "0.01"
  }
}

export function commonCurrency(currencies: readonly string[]): string | null {
  const codes = new Set(currencies.map(code => code.toUpperCase()))
  return codes.size > 1 ? null : codes.values().next().value ?? defaultCurrency()
}

export function regionalDateFormatter(locale: string | undefined, options: Intl.DateTimeFormatOptions) {
  return new Intl.DateTimeFormat(displayLocale(locale), {
    ...options, timeZone: region.timeZone, calendar: "gregory", hourCycle: "h23", numberingSystem: "latn",
  })
}

export function regionalDayKey(date: Date): string {
  const parts = regionalDateFormatter("en-US", { day: "2-digit", month: "2-digit", year: "numeric" }).formatToParts(date)
  return ["year", "month", "day"].map(key => parts.find(p => p.type === key)?.value).join("-")
}

export function regionalDate(date: Date, locale?: string) {
  if (isArabic(locale)) return regionalDayKey(date).split("-").reverse().join("/")
  return regionalDateFormatter(locale, { day: "2-digit", month: "short", year: "numeric" }).format(date)
}

export function regionalHour(date: Date): number {
  return Number(regionalDateFormatter("en-US", { hour: "2-digit" }).format(date))
}
