import type { PagedResponse } from "@/lib/api-types"
import { apiFetch } from "@/lib/api-client"
import { post, segment, search } from "./transport"
import { normalizeBrandAssets, type BrandUpload } from "@/lib/branding-assets"
export type { PagedResponse } from "@/lib/api-types"

export type TenantExpiryState = "Active" | "InGrace" | "Expired" | (string & Record<never, never>);
export type TenantDto = {
    id: string;
    name: string;
    adminEmail: string;
    isActive: boolean;
    validUpto: string;
    issuer?: string;
    plan?: string | null;
    expiryState?: TenantExpiryState;
    graceEndsUtc?: string;
};
export type ListTenantsParams = {
    pageNumber?: number;
    pageSize?: number;
    sort?: string;
};
export type CreateTenantInput = {
    id: string;
    name: string;
    adminEmail: string;
    adminPassword: string;
    issuer: string;
    connectionString?: string | null;
    planKey?: string | null;
};
export type RenewTenantResponse = {
    tenantId: string;
    validUpto: string;
    planKey: string;
    planChanged: boolean;
};
export type AdjustTenantValidityResponse = {
    tenantId: string;
    validUpto: string;
};
export type CreateTenantResponse = {
    id: string;
    provisioningCorrelationId?: string;
    status?: string;
};
export type TenantLifecycleResult = {
    tenantId: string;
    isActive: boolean;
};
export type TenantProvisioningStep = {
    step: string;
    status: string;
    startedUtc?: string | null;
    completedUtc?: string | null;
    error?: string | null;
};
export type TenantProvisioningStatus = {
    tenantId: string;
    status: string;
    correlationId: string;
    currentStep?: string | null;
    error?: string | null;
    createdUtc: string;
    startedUtc?: string | null;
    completedUtc?: string | null;
    steps: TenantProvisioningStep[];
};
export type PaletteDto = {
    primary: string;
    secondary: string;
    tertiary: string;
    background: string;
    surface: string;
    error: string;
    warning: string;
    success: string;
    info: string;
};
export type BrandAssetsDto = {
    logo?: BrandUpload;
    logoDark?: BrandUpload;
    favicon?: BrandUpload;
    logoUrl?: string | null;
    logoDarkUrl?: string | null;
    faviconUrl?: string | null;
    deleteLogo?: boolean;
    deleteLogoDark?: boolean;
    deleteFavicon?: boolean;
};
export type TypographyDto = {
    fontFamily: string;
    headingFontFamily: string;
    fontSizeBase: number;
    lineHeightBase: number;
};
export type LayoutDto = {
    borderRadius: string;
    defaultElevation: number;
};
export type TenantThemeDto = {
    hasStoredTheme?: boolean;
    lightPalette: PaletteDto;
    darkPalette: PaletteDto;
    brandAssets: BrandAssetsDto;
    typography: TypographyDto;
    layout: LayoutDto;
    isDefault: boolean;
};

const base = "/tenants/"
const resource = (id: string) => base + segment(id)
const theme = base + "theme"

export function listTenants(params: ListTenantsParams = {}) {
  return apiFetch<PagedResponse<TenantDto>>(search(base, {
    PageNumber: params.pageNumber ?? 1, PageSize: params.pageSize ?? 10, Sort: params.sort,
  }))
}

export const getTenantStatus = (id: string) => apiFetch<TenantDto>(resource(id) + "/status")
export const getTenantProvisioningStatus = (id: string) => apiFetch<TenantProvisioningStatus>(resource(id) + "/provisioning")
export const createTenant = (input: CreateTenantInput) => post<CreateTenantResponse>(base, input)
export const renewTenant = (id: string, planKey?: string | null) =>
  post<RenewTenantResponse>(resource(id) + "/renew", { tenantId: id, planKey: planKey || null })
export function adjustTenantValidity(id: string, validUpto: string) {
  const midnight = new Date(validUpto.slice(0, 10) + "T00:00:00.000Z").toISOString()
  return post<AdjustTenantValidityResponse>(resource(id) + "/adjust-validity", { tenantId: id, validUpto: midnight })
}

export const changeTenantActivation = (id: string, isActive: boolean) =>
  post<TenantLifecycleResult>(resource(id) + "/activation", { tenantId: id, isActive })
export const retryTenantProvisioning = (id: string) => post<TenantProvisioningStatus>(resource(id) + "/provisioning/retry")

export const DEFAULT_LIGHT_PALETTE: PaletteDto = {
  primary: "#2563EB", secondary: "#0F172A", tertiary: "#6366F1", background: "#F8FAFC", surface: "#FFFFFF",
  error: "#DC2626", warning: "#F59E0B", success: "#16A34A", info: "#0284C7",
}
export const DEFAULT_DARK_PALETTE: PaletteDto = {
  primary: "#38BDF8", secondary: "#94A3B8", tertiary: "#818CF8", background: "#0B1220", surface: "#111827",
  error: "#F87171", warning: "#FBBF24", success: "#22C55E", info: "#38BDF8",
}

export async function getTenantTheme(tenantId: string) {
  const result = normalizeBrandAssets(await apiFetch<TenantThemeDto>(theme, { headers: { tenant: tenantId } }))
  const legacy = !result.hasStoredTheme && Object.entries(DEFAULT_LIGHT_PALETTE)
    .every(([key, expected]) => result.darkPalette?.[key as keyof PaletteDto]?.toLowerCase() === expected.toLowerCase())
  return {
    ...result,
    lightPalette: { ...DEFAULT_LIGHT_PALETTE, ...result.lightPalette },
    darkPalette: { ...DEFAULT_DARK_PALETTE, ...(!legacy && result.darkPalette) },
  }
}

export function updateTenantTheme(tenantId: string, input: TenantThemeDto) {
  return apiFetch<void>(theme, { method: "PUT", headers: { tenant: tenantId }, body: JSON.stringify(input) })
}

export const resetTenantTheme = (tenantId: string) =>
  post<void>(theme + "/reset", {}, { headers: { tenant: tenantId } })
