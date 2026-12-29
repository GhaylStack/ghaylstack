export type RegionalSettings = {
    defaultCurrency: string;
    callingCode: string;
    timeZone: string;
    walletCurrencyAware: boolean;
};

import { activeLanguage, supportedLanguage } from "@/i18n";
const defaults: RegionalSettings = {
  defaultCurrency:"OMR", callingCode:"+968", timeZone:"Asia/Muscat", walletCurrencyAware:true,
};
let region = { ...defaults };
export function configureRegional(value?: Partial<RegionalSettings> | null) {
  region = { ...defaults, walletCurrencyAware: value?.walletCurrencyAware !== false };
  if (value?.callingCode && /^\+[1-9]\d{0,2}$/.test(value.callingCode)) region.callingCode = value.callingCode;
  if (value?.defaultCurrency && /^[A-Z]{3}$/.test(value.defaultCurrency)) region.defaultCurrency = value.defaultCurrency;
  if (value?.timeZone) {
    try { new Intl.DateTimeFormat("en-US",{timeZone:value.timeZone}); region.timeZone = value.timeZone; }
    catch { /* Retain the installation default. */ }
  }
}
export const defaultCurrency = () => region.defaultCurrency;
export const canRequestTopup = (currency:string, supportsCurrencyAwareTopups?: boolean) =>
  currency === "USD" || (region.walletCurrencyAware && supportsCurrencyAwareTopups === true);
export const defaultCallingCode = () => region.callingCode;
export const phonePlaceholder = () => region.callingCode + " 9123 4567";
function culture(locale?:string) {
  if(!locale) return activeLanguage();
  try {
    return supportedLanguage(locale) ?? Intl.NumberFormat.supportedLocalesOf([locale])[0] ?? activeLanguage();
  } catch {
    return activeLanguage();
  }
}
export const isArabic = (locale?: string) => culture(locale) === "ar-OM";
export const latinDigits = (value:string) => value.replace(/[٠-٩۰-۹]/g, n => String(n.charCodeAt(0) & 15));
export function normalizePhone(value?:string|null) {
  const number = latinDigits(value ?? "").replace(/[\s().-]/g,"").replace(/^00/,"+");
  if (!number || number === region.callingCode) return undefined;
  if (region.callingCode === "+968" && /^\d{8}$/.test(number)) return "+968"+number;
  return number;
}
export function validPhone(value?:string|null) {
  const number = normalizePhone(value);
  return !number || (number.startsWith("+968") ? /^\+968\d{8}$/.test(number) : /^\+[1-9]\d{6,14}$/.test(number));
}
export function regionalNumber(value:number, locale?:string, options?:Intl.NumberFormatOptions) {
  return new Intl.NumberFormat(culture(locale),{...options,numberingSystem:"latn"}).format(value);
}
export const omrNumber = (amount:number, locale?:string) =>
  regionalNumber(amount,locale,{minimumFractionDigits:3,maximumFractionDigits:3});
export function regionalMoney(amount:number,currency:string,locale?:string) {
  if (currency === "OMR") return "OMR "+omrNumber(amount,locale);
  try { return regionalNumber(amount,locale,{style:"currency",currency}); }
  catch { return currency+" "+regionalNumber(amount,locale,{minimumFractionDigits:2,maximumFractionDigits:2}); }
}
export function currencyStep(currency:string) {
  try {
    const digits = new Intl.NumberFormat("en-US",{style:"currency",currency}).resolvedOptions().maximumFractionDigits ?? 2;
    return (10 ** -digits).toFixed(digits);
  } catch { return "0.01"; }
}
export function commonCurrency(currencies:readonly string[]) {
  return currencies.every(c => c === currencies[0]) ? currencies[0] ?? defaultCurrency() : null;
}
export function regionalDateFormatter(locale:string|undefined,options:Intl.DateTimeFormatOptions) {
  return new Intl.DateTimeFormat(culture(locale),{
    ...options,numberingSystem:"latn",calendar:"gregory",hourCycle:"h23",timeZone:region.timeZone,
  });
}
const parts = (date: Date) => Object.fromEntries(regionalDateFormatter("en-US",{
  year:"numeric", month:"2-digit", day:"2-digit", hour:"2-digit",
}).formatToParts(date).map(part => [part.type, part.value]));
export function regionalDate(date:Date,locale?:string) {
  if (!isArabic(locale)) return regionalDateFormatter(locale,{day:"2-digit",month:"short",year:"numeric"}).format(date);
  const {day,month,year} = parts(date);
  return [day,month,year].join("/");
}
export function regionalDayKey(date:Date) {
  const {day,month,year} = parts(date);
  return [year,month,day].join("-");
}
export function regionalHour(date:Date) { return Number(parts(date).hour); }
