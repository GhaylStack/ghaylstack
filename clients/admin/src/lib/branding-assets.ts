import type { TenantThemeDto } from "@/api/tenants"
import { env } from "@/env"

export type BrandUpload = {
    fileName: string;
    contentType: string;
    data: number[];
};
export type AssetSlot = "logo" | "logoDark" | "favicon";
export type BrandFiles = Partial<Record<AssetSlot, File>>;

export const isPaletteColor = (value: unknown): value is string =>
  typeof value === "string" && /^#[\da-f]{6}(?:[\da-f]{2})?$/i.test(value)

function trustedOrigin(url: URL) {
  const { protocol, hostname, origin, username, password } = url
  if (username || password || !/^https?:$/.test(protocol)) return false
  const sameSite = origin === location.origin
  const loopback = ["localhost", "127.0.0.1", "[::1]"].includes(hostname)
  if (protocol !== "https:" && !sameSite && !loopback) return false
  if (sameSite || origin === new URL(env.apiBase || "/", location.origin).origin) return true
  if (import.meta.env.DEV && origin === "http://localhost:9000" &&
      ["localhost", "127.0.0.1", "[::1]"].includes(location.hostname)) return true
  return env.brandingAssetOrigins.some(value => {
    try {
      const config = new URL(value)
      return !config.username && !config.password && config.origin === origin
    } catch {
      return false
    }
  })
}

export function safeBrandAsset(value?: string | null): string | undefined {
  if (!value || value.length > 2048 || value.startsWith("//") || /[\\\s\p{Cc}]/u.test(value)) return
  if (/(?:^|\/)(?:\.|%2e){1,2}(?:\/|$)|%5c|%2f/i.test(value.split(/[?#]/)[0])) return
  if (/^\/?uploads\/tenanttheme\//i.test(value)) {
    if (!/^\/?uploads\/tenanttheme\/[0-9a-f]{32}_[a-z0-9][a-z0-9._-]*$/i.test(value)) return
    return env.apiBase + "/" + value.replace(/^\//, "")
  }
  if (value.startsWith("/")) return env.apiBase + value
  if (!/^https?:\/\/[^/]/i.test(value)) return
  try {
    return trustedOrigin(new URL(value)) ? value : undefined
  } catch {
    return
  }
}

export async function withBrandUploads(theme: TenantThemeDto, files: BrandFiles): Promise<TenantThemeDto> {
  const brandAssets = { ...theme.brandAssets }
  for (const slot of ["logo", "logoDark", "favicon"] as const) {
    const file = files[slot]
    if (!file) continue
    brandAssets[slot] = {
      fileName: file.name, contentType: file.type, data: Array.from(new Uint8Array(await file.arrayBuffer())),
    }
  }
  return { ...theme, brandAssets }
}

export function normalizeBrandAssets(theme: TenantThemeDto): TenantThemeDto {
  const brandAssets = { ...theme.brandAssets }
  for (const name of ["logoUrl", "logoDarkUrl", "faviconUrl"] as const) {
    if (brandAssets[name]) brandAssets[name] = safeBrandAsset(brandAssets[name]) ?? null
  }
  return { ...theme, brandAssets }
}
