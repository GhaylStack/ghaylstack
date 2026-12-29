export type FontOption = {
    id: string;
    label: string;
    description: string;
    family: string;
    sample?: string;
};
export type AccentOption = {
    id: string;
    label: string;
    description: string;
    swatch: string;
};
export type DensityMode = "comfortable" | "compact";
export type CustomAccentSpec = {
    h: number;
    c: number;
};

export const DEFAULT_FONT = "figtree";
export const DEFAULT_ACCENT = "sky";
export const CUSTOM_ACCENT_ID = "custom";
export const FONT_STORAGE_KEY = "GhaylStack.font";
export const ACCENT_STORAGE_KEY = "GhaylStack.accent";
export const CUSTOM_ACCENT_STORAGE_KEY = "GhaylStack.accent.custom";
export const DENSITY_STORAGE_KEY = "GhaylStack.density";
export const DEFAULT_DENSITY:DensityMode = "comfortable";
export const DEFAULT_CUSTOM_ACCENT:CustomAccentSpec = {h:12,c:1};
export const fonts:FontOption[] = Object.entries({
  geist:"Geist", "inter-tight":"Inter Tight","dm-sans":"DM Sans","ibm-plex":"IBM Plex Sans",
  manrope:"Manrope","plus-jakarta":"Plus Jakarta Sans",outfit:"Outfit",sora:"Sora",lexend:"Lexend",
  figtree:"Figtree",onest:"Onest","roboto-flex":"Roboto Flex",
}).map(([id,label])=>({id,label,description:label,family:'"'+label+'", sans-serif'}));
export const accents:AccentOption[] = Object.entries({
  rose:"#e11d48",indigo:"#4f46e5",violet:"#7c3aed",sky:"#0284c7",emerald:"#059669",amber:"#d97706",custom:"#dd4b63",
}).map(([id,swatch])=>({id,swatch,label:id.charAt(0).toUpperCase()+id.slice(1),description:id}));
export function ensureLazyFontsLoaded() {
  const href = "/fonts/appearance-fonts.css";
  if (document.querySelector('link[href="'+href+'"]')) return;
  const link = document.createElement("link");
  link.rel="stylesheet";link.href=href;
  document.head.append(link);
}
export function clampAccent(value:CustomAccentSpec):CustomAccentSpec {
  const hue = Number.isFinite(value?.h) ? value.h : DEFAULT_CUSTOM_ACCENT.h;
  const c = Number.isFinite(value?.c) ? value.c : DEFAULT_CUSTOM_ACCENT.c;
  return {h:((hue%360)+360)%360,c:Math.min(1.4,Math.max(.4,c))};
}
export const stops = [50,100,200,300,400,500,600,700,800,900,950];
export function buildCustomBrandStops(spec:CustomAccentSpec) {
  const {h,c} = clampAccent(spec);
  const lightness = [97,94,88,81,72,64,55,47,40,34,23];
  const saturation = [.015,.035,.067,.109,.151,.185,.198,.173,.140,.112,.074];
  return stops.map((step,index)=>({
    var:"--color-brand-"+step,
    value:`oklch(${lightness[index]}% ${(saturation[index]*c).toFixed(4)} ${h})`,
  }));
}
