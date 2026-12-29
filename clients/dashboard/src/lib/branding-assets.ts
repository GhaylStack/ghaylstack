import type { TenantThemeDto } from "@/api/tenants";
export type BrandUpload = {
    fileName: string;
    contentType: string;
    data: number[];
};
export type AssetSlot = "logo" | "logoDark" | "favicon";
export type BrandFiles = Partial<Record<AssetSlot, File>>;

import { env } from "@/env";
const slots = ["logo","logoDark","favicon"] as const;
const loopback = (host:string) => ["localhost","127.0.0.1","[::1]"].includes(host);
export const isPaletteColor = (value:unknown):value is string => typeof value === "string" && /^#[a-f0-9]{6}([a-f0-9]{2})?$/i.test(value);

function unsafe(value:string) {
  return value.length > 2048 || /[\s\\\u0000-\u001F\u007F]/.test(value) ||
    value.startsWith("//") || /(?:^|\/)\.{1,2}(?:\/|$)/.test(value);
}

export function httpAsset(value?: string|null):URL|undefined {
  if (typeof value !== "string" || !value || unsafe(value)) return;
  try {
    if (unsafe(decodeURIComponent(value.split(/[?#]/,1)[0]))) return;
    if (!value.startsWith("/") && !/^https?:\/\/[^/]/i.test(value)) return;
    const endpoint = new URL(env.apiBase || "/",location.origin);
    const parsed = new URL(value,endpoint);
    if (parsed.username || parsed.password || !/^https?:$/.test(parsed.protocol)) return;
    if (parsed.protocol !== "https:" && parsed.origin !== location.origin && !loopback(parsed.hostname)) return;
    return parsed;
  } catch { return; }
}
export function safeBrandAsset(value?:string|null) {
  if (typeof value !== "string" || !value) return;
  const candidate = /^\/?uploads\/tenanttheme\//i.test(value)
    ? /^\/?uploads\/tenanttheme\/[a-f0-9]{32}_[\w-][\w.-]*$/i.test(value) ? "/"+value.replace(/^\//,"") : ""
    : value;
  const asset = httpAsset(candidate);
  if (!asset) return;
  const trusted = [location.origin,new URL(env.apiBase || "/",location.origin).origin];
  if (import.meta.env.DEV && loopback(location.hostname)) trusted.push("http://localhost:9000");
  for (const entry of env.brandingAssetOrigins) {
    try {
      const url = new URL(entry);
      if (!url.username && !url.password && /^https?:$/.test(url.protocol)) trusted.push(url.origin);
    } catch { /* Ignore an invalid origin in the deployment allowlist. */ }
  }
  if (trusted.includes(asset.origin)) return asset.href;
}
export function normalizeBrandAssets(theme:TenantThemeDto):TenantThemeDto {
  const brandAssets = {...theme.brandAssets};
  for (const slot of slots) {
    const key = `${slot}Url` as const;
    if (brandAssets[key]) brandAssets[key] = safeBrandAsset(brandAssets[key]) ?? null;
  }
  return {...theme,brandAssets};
}
export async function withBrandUploads(theme:TenantThemeDto,files:BrandFiles) {
  const result = normalizeBrandAssets(theme);
  await Promise.all(slots.map(async slot => {
    const file = files[slot];
    if (!file) return;
    result.brandAssets[slot] = {
      fileName:file.name, contentType:file.type || "application/octet-stream",
      data:Array.from(new Uint8Array(await file.arrayBuffer())),
    };
  }));
  return result;
}
