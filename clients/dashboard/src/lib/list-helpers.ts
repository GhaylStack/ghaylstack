import i18n from "@/i18n";
import { isArabic,regionalDate,regionalDateFormatter,regionalNumber,regionalMoney } from "./regional";

type Stamp = string | null | undefined;
function show(value:Stamp, render:(date: Date) => string) {
  if (!value) return "—";
  const date = new Date(value);
  return Number.isNaN(date.valueOf()) ? value : render(date);
}
export const formatDate = (iso:Stamp,locale?:string) => show(iso,date => regionalDate(date,locale));
export const formatDateMono = (iso:Stamp,locale?:string) => show(iso,date =>
  regionalDate(date,locale).replace(/[,،]/g,"").toUpperCase());
export const formatDateTimeMono = (iso:Stamp,locale?:string) => show(iso,date =>
  formatDateMono(iso,locale)+" · "+regionalDateFormatter(locale,{hour:"2-digit",minute:"2-digit"}).format(date));
export const formatTimestamp = (iso:Stamp,locale?:string) => show(iso,date =>
  isArabic(locale) ? formatDateTimeMono(iso,locale)
    : regionalDateFormatter(locale,{dateStyle:"short",timeStyle:"medium"}).format(date));
export const formatNumber = regionalNumber;
export const formatMoney = regionalMoney;
export const pad2 = (n:number) => String(n).padStart(2,"0");
export const slugify = (value:string) => value.toLowerCase().replace(/[^a-z0-9]+/g,"-").replace(/^-|-$/g,"");
export function formatRelative(iso:Stamp) {
  const ms = Date.now() - Date.parse(iso || "");
  if (!Number.isFinite(ms) || ms < 0) return "";
  for (const [unit,seconds] of [["years",31536000],["months",2592000],["days",86400],["hours",3600],["minutes",60]] as const) {
    const n = Math.floor(ms / (seconds*1000));
    if (n > 0) return i18n.t("relative."+unit+"Ago",{n:regionalNumber(n)});
  }
  return i18n.t("relative.justNow");
}
export function describe(err:unknown) {
  return err instanceof Error && err.message ? err.message :
    typeof err === "string" && err ? err : i18n.t("errorBand.failure");
}
