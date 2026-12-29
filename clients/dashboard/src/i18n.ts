import i18n from "i18next";
import { initReactI18next } from "react-i18next";
import { read, write } from "./lib/storage";
import { missingKeyFallback } from "./lib/i18n-fallback";

export const SUPPORTED = ["ar-OM","en-US"] as const;
type Language = typeof SUPPORTED[number];
export type LazyNamespace = "settings" | "identity" | "overview" | "subscription" | "activity" |
  "workflows" | "reports" | "organizations" | "catalog" | "tickets" | "files" | "audits" |
  "commandPalette" | "system" | "chat" | "health";
const initial = ["common", "auth", "notifications"] as const;
export type Catalogs = Record<typeof initial[number] | LazyNamespace, Record<string,string>>;
export const NAMESPACES: string[] = ["activity","audits","auth","catalog","chat","commandPalette","common","files","health","identity","notifications","organizations","overview","reports","settings","subscription","system","tickets","workflows"];
const preference = "GhaylStack.dashboard.lng";
const english = import.meta.glob<Record<string,string>>("./locales/en-US/*.json", {import:"default"});
const arabic = import.meta.glob<Record<string,string>>("./locales/ar-OM/*.json", {import:"default"});
const wanted = new Set<string>(initial);
const inFlight = new Map<string, Promise<void>>();
let intent = 0;
let current: Language = "en-US";

export function supportedLanguage(tag?: string | null): Language | undefined {
  if (!tag || !/^(ar|en)(?:-[a-z0-9]{1,8})*$/i.test(tag)) return undefined;
  return tag.slice(0,2).toLowerCase() === "ar" ? "ar-OM" : "en-US";
}
export function activeLanguage() { return current; }

function load(key: string, start: () => Promise<void>) {
  const pending = inFlight.get(key);
  if (pending) return pending;
  const job = start().finally(() => inFlight.delete(key));
  inFlight.set(key, job);
  return job;
}

async function namespace(lang:Language,name:string) {
  if (i18n.hasResourceBundle(lang,name)) return;
  await load(lang+"/"+name,async () => {
    const sources = lang==="ar-OM" ? arabic : english;
    const catalog = await sources["./locales/"+lang+"/"+name+".json"]();
    i18n.addResourceBundle(lang,name,catalog);
  });
}

export async function loadNamespaces(namespaces: readonly LazyNamespace[]) {
  for (const name of namespaces) wanted.add(name);
  await Promise.all(namespaces.map(async name=>{
    await namespace("en-US",name);
    if(current!=="en-US") await namespace(current,name);
  }));
}

function apply(lang: Language) {
  current = lang;
  document.documentElement.lang = lang;
  document.documentElement.dir = lang === "ar-OM" ? "rtl" : "ltr";
}

export async function changeLanguage(tag: string, signal?:AbortSignal) {
  const ticket = ++intent;
  const lang = supportedLanguage(tag);
  if (!lang) return false;
  try {
    // A route may start loading while the user changes language.
    while(ticket===intent && !signal?.aborted) {
      const missing = Array.from(wanted).filter(name=>!i18n.hasResourceBundle(lang,name));
      if(!missing.length) break;
      await Promise.all(missing.map(name=>namespace(lang,name)));
    }
    if (ticket !== intent || signal?.aborted) return false;
    apply(lang);
    await i18n.changeLanguage(lang);
    if (ticket !== intent || signal?.aborted) return false;
    write(preference,lang);
    return true;
  } catch { return false; }
}

export async function initI18n(deploymentDefault: string) {
  const query = new URLSearchParams(location.search);
  const requested = [query.get("culture"),read(preference),navigator.language,deploymentDefault]
    .map(supportedLanguage).find(Boolean) ?? "en-US";
  const bundles = await Promise.all(initial.map(async name =>
    [name, await english["./locales/en-US/" + name + ".json"]()] as const));
  await i18n.use(initReactI18next).init({
    resources: {"en-US":Object.fromEntries(bundles)}, lng:"en-US", fallbackLng:"en-US",
    supportedLngs:[...SUPPORTED], load:"currentOnly", ns:NAMESPACES, defaultNS:"common",
    keySeparator:false, interpolation:{escapeValue:false},
    parseMissingKeyHandler: (key, fallback) => missingKeyFallback(key, fallback),
  });
  i18n.services.formatter?.add("number", (value, lng) =>
    new Intl.NumberFormat(supportedLanguage(lng),{numberingSystem:"latn"}).format(Number(value)));
  apply("en-US");
  await changeLanguage(requested);
}
export default i18n;
