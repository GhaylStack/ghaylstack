import { configureRegional, type RegionalSettings } from "@/lib/regional";

const defaults = {
  brandingAssetOrigins: [] as readonly string[],
  apiBase: "",
  defaultTenant: "root",
  demoMode: false,
  inactivityIdleMs: 1_200_000,
  inactivityWarningMs: 60_000,
  defaultLanguage: "en-US",
};
export const env: Readonly<typeof defaults> = { ...defaults };

function apiOrigin(input: unknown) {
  if (typeof input !== "string" || !input.trim()) return "";
  const url = new URL(input, location.origin);
  if (url.username || url.password || !/^https?:$/.test(url.protocol) ||
    (url.protocol === "http:" && location.protocol === "https:")) throw new Error("Invalid API address");
  return (url.origin === location.origin ? "" : url.origin) + url.pathname.replace(/\/+$/,"");
}

export async function loadRuntimeConfig() {
  const response = await fetch("/config.json",{mode:"same-origin", cache:"no-store", redirect:"error"});
  if (!response.ok) throw new Error("Configuration unavailable");
  const config: Partial<typeof defaults> & { regional?: Partial<RegionalSettings> } = await response.json();
  const duration = (value: unknown, fallback: number) =>
    typeof value === "number" && Number.isSafeInteger(value) && value > 0 ? value : fallback;
  const strings = (value: unknown) => typeof value === "string" ? value.trim() : "";
  configureRegional(config.regional);
  Object.assign(env, defaults, {
    apiBase:apiOrigin(config.apiBase),
    brandingAssetOrigins: Array.isArray(config.brandingAssetOrigins)
      ? config.brandingAssetOrigins.filter(origin => typeof origin === "string") : [],
    defaultTenant:strings(config.defaultTenant) || defaults.defaultTenant,
    defaultLanguage:strings(config.defaultLanguage) || defaults.defaultLanguage,
    demoMode: import.meta.env.DEV && config.demoMode === true,
    inactivityIdleMs:duration(config.inactivityIdleMs,defaults.inactivityIdleMs),
    inactivityWarningMs:duration(config.inactivityWarningMs,defaults.inactivityWarningMs),
  });
}
