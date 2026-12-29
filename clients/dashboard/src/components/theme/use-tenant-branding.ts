import {useLayoutEffect} from "react";
import {useQuery} from "@tanstack/react-query";
import {useAuth,useAccess} from "@/auth/use-auth";
import {getTenantTheme,DEFAULT_LIGHT_PALETTE,DEFAULT_DARK_PALETTE,type PaletteDto} from "@/api/tenants";
import {safeBrandAsset,isPaletteColor} from "@/lib/branding-assets";
import {useTheme} from "./theme-provider";
import {stops} from "./appearance-options";

export function useTenantTheme() {
  const {user,impersonation,isAuthenticated} = useAuth();
  const can = useAccess();
  const canView = isAuthenticated && !!user?.tenant && !!user.id && can("Tenants.ViewTheme");
  const actor = impersonation && JSON.stringify([impersonation.actorTenant,impersonation.actorUserId]);
  const queryKey = ["tenant",user?.tenant,"theme",user?.id,actor ?? undefined] as const;
  const query = useQuery({queryKey,queryFn:({signal})=>getTenantTheme(signal),enabled:canView,refetchOnWindowFocus:"always"});
  return {query,queryKey,canView};
}
const variables:Record<keyof PaletteDto,string[]> = {
  primary:["--primary","--ring","--color-primary","--color-ring"],
  secondary:["--secondary","--color-secondary"],tertiary:["--accent","--color-accent"],
  background:["--background","--color-background"],surface:["--card","--color-card","--surface"],
  error:["--error","--color-destructive"],warning:["--warning","--color-warning"],
  success:["--success","--color-success"],info:["--info","--color-info"],
};
function rules(palette:PaletteDto,defaults:PaletteDto) {
  const declarations:string[] = [];
  for(const field of Object.keys(variables) as (keyof PaletteDto)[]) {
    const value = palette[field];
    if (!isPaletteColor(value) || value.toLowerCase()===defaults[field].toLowerCase()) continue;
    for (const key of variables[field]) declarations.push(key+":"+value+"!important");
    if (field==="primary") {
      for (const step of stops) {
        const end = step<500 ? "white":"black";
        const percent = Math.round(Math.abs(500-step)*.19);
        declarations.push(`--color-brand-${step}:color-mix(in srgb,${end} ${percent}%,${value})!important`);
      }
    }
  }
  return declarations.length ? ":root{"+declarations.join(";")+"}" : "";
}
export function useTenantBranding() {
  const {query,canView} = useTenantTheme();
  const dark = useTheme().resolved==="dark";
  const theme = canView && !query.isError ? query.data : undefined;
  const assets = theme?.brandAssets;
  const icon = safeBrandAsset(assets?.faviconUrl);
  const logo = (dark && safeBrandAsset(assets?.logoDarkUrl)) || safeBrandAsset(assets?.logoUrl);
  const css = theme && !theme.isDefault
    ? rules(dark ? theme.darkPalette:theme.lightPalette,dark ? DEFAULT_DARK_PALETTE:DEFAULT_LIGHT_PALETTE) : "";
  useLayoutEffect(()=>{
    if (!css) return;
    const style = document.createElement("style");
    style.dataset.tenantPalette = "";
    style.textContent = css;
    document.head.append(style);
    return ()=>style.remove();
  },[css]);
  useLayoutEffect(()=>{
    if (!icon) return;
    const previous = Array.from(document.querySelectorAll<HTMLLinkElement>('link[rel~="icon"]'));
    previous.forEach(node=>node.remove());
    const link = document.createElement("link");
    link.rel="icon";link.href=icon;link.dataset.tenantIcon="";
    document.head.append(link);
    return ()=>{link.remove();document.head.append(...previous);};
  },[icon]);
  return logo;
}
