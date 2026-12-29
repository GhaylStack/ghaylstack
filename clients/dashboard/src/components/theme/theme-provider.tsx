import { type ReactNode } from "react";
import { type CustomAccentSpec, type DensityMode } from "@/components/theme/appearance-options";
export type ThemeMode = "light" | "dark" | "system";
type ResolvedTheme = "light" | "dark";
type ThemeContextValue = {
    mode: ThemeMode;
    resolved: ResolvedTheme;
    setMode: (mode: ThemeMode) => void;
    font: string;
    setFont: (id: string) => void;
    accent: string;
    setAccent: (id: string) => void;
    customAccent: CustomAccentSpec;
    setCustomAccent: (spec: CustomAccentSpec) => void;
    density: DensityMode;
    setDensity: (next: DensityMode) => void;
    reducedMotion: boolean;
    setReducedMotion: (next: boolean) => void;
};

import {createContext,useContext,useLayoutEffect,useState,useSyncExternalStore} from "react";
import {read,write} from "@/lib/storage";
import {
  accents,fonts,ensureLazyFontsLoaded,clampAccent,buildCustomBrandStops,
  DEFAULT_FONT,DEFAULT_ACCENT,DEFAULT_CUSTOM_ACCENT,DEFAULT_DENSITY,ACCENT_STORAGE_KEY,
  CUSTOM_ACCENT_STORAGE_KEY,DENSITY_STORAGE_KEY,FONT_STORAGE_KEY,
} from "./appearance-options";
const Theme = createContext<ThemeContextValue|null>(null);
const modeKey = "GhaylStack.theme",motionKey = "GhaylStack.reduce-motion";
const hues:Record<string,number> = {rose:17,indigo:277,violet:293,sky:237,emerald:162,amber:65};
const media = window.matchMedia("(prefers-color-scheme: dark)");
function subscribe(listener:()=>void) {
  media.addEventListener("change",listener);
  return ()=>media.removeEventListener("change",listener);
}
function readAccent() {
  try {return clampAccent(JSON.parse(read(CUSTOM_ACCENT_STORAGE_KEY) ?? "null"));}
  catch {return DEFAULT_CUSTOM_ACCENT;}
}
function usePreference<T extends string>(key:string,allowed:readonly T[],fallback:T):[T,(next:T)=>void] {
  const [value,setValue] = useState<T>(()=>allowed.find(item=>item===read(key)) ?? fallback);
  return [value,next=>{if(allowed.includes(next)){write(key,next);setValue(next);}}];
}
export function ThemeProvider({children}:{children:ReactNode}) {
  const [mode,setMode] = usePreference<ThemeMode>(modeKey,["system","dark","light"],"system");
  const [font,setFont] = usePreference(FONT_STORAGE_KEY,fonts.map(item=>item.id),DEFAULT_FONT);
  const [accent,setAccent] = usePreference(ACCENT_STORAGE_KEY,accents.map(item=>item.id),DEFAULT_ACCENT);
  const [density,setDensity] = usePreference<DensityMode>(DENSITY_STORAGE_KEY,["comfortable","compact"],DEFAULT_DENSITY);
  const [motion,setMotion] = usePreference(motionKey,["true","false"],"false");
  const [customAccent,setCustom] = useState(readAccent);
  const dark = useSyncExternalStore(subscribe,()=>media.matches);
  const resolved:ResolvedTheme = mode==="system" ? (dark ? "dark":"light") : mode;
  const reducedMotion = motion==="true";
  useLayoutEffect(()=>{
    const root = document.documentElement;
    root.classList.toggle("dark",resolved==="dark");
    root.classList.toggle("density-compact",density==="compact");
    root.classList.toggle("reduce-motion",reducedMotion);
    for (const option of accents) root.classList.toggle("accent-"+option.id,option.id===accent);
    root.style.colorScheme = resolved;
    const selected = fonts.find(item=>item.id===font);
    if (font !== DEFAULT_FONT) ensureLazyFontsLoaded();
    root.style.setProperty("--latin-font",selected?.family ?? "Figtree, sans-serif");
    root.dataset.font = font;
    const colors = buildCustomBrandStops(accent==="custom" ? customAccent : {h:hues[accent],c:1});
    for(const color of colors) root.style.setProperty(color.var,color.value);
  },[font,accent,density,customAccent,reducedMotion,resolved]);
  const setCustomAccent = (input:CustomAccentSpec) => {
    const next = clampAccent(input);
    write(CUSTOM_ACCENT_STORAGE_KEY,JSON.stringify(next));
    setCustom(next);
  };
  return <Theme.Provider value={{mode,setMode,resolved,font,setFont,accent,setAccent,customAccent,setCustomAccent,
    density,setDensity,reducedMotion,setReducedMotion:next=>setMotion(next ? "true":"false")}}>{children}</Theme.Provider>;
}
export function useTheme() {
  const ctx = useContext(Theme);
  if (!ctx) throw new Error("Missing ThemeProvider");
  return ctx;
}
