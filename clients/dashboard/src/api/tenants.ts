import { type BrandUpload } from "@/lib/branding-assets";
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

import { get,send } from "./http";
import {normalizeBrandAssets} from "@/lib/branding-assets";
export const DEFAULT_LIGHT_PALETTE:PaletteDto = {
  "primary": "#2563EB",
  "secondary": "#0F172A",
  "tertiary": "#6366F1",
  "background": "#F8FAFC",
  "surface": "#FFFFFF",
  "error": "#DC2626",
  "warning": "#F59E0B",
  "success": "#16A34A",
  "info": "#0284C7"
};
export const DEFAULT_DARK_PALETTE:PaletteDto = {
  "primary": "#38BDF8",
  "secondary": "#94A3B8",
  "tertiary": "#818CF8",
  "background": "#0B1220",
  "surface": "#111827",
  "error": "#F87171",
  "warning": "#FBBF24",
  "success": "#22C55E",
  "info": "#38BDF8"
};

export async function getTenantTheme(signal?:AbortSignal):Promise<TenantThemeDto> {
  const theme = await get<TenantThemeDto>("/tenants/theme",{signal});
  const legacy = !theme.hasStoredTheme && Object.entries(DEFAULT_LIGHT_PALETTE)
    .every(([key,value]) => theme.darkPalette?.[key as keyof PaletteDto]?.toUpperCase() === value);
  return normalizeBrandAssets({
    ...theme,
    lightPalette:{...DEFAULT_LIGHT_PALETTE,...theme.lightPalette},
    darkPalette:legacy ? {...DEFAULT_DARK_PALETTE} : {...DEFAULT_DARK_PALETTE,...theme.darkPalette},
  });
}
export const updateTenantTheme = (theme:TenantThemeDto) => send<void>("PUT","/tenants/theme",normalizeBrandAssets(theme));
export const resetTenantTheme = () => send<void>("POST","/tenants/theme/reset");
