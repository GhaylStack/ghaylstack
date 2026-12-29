import { type ReactNode } from "react";
type CommandPaletteContextValue = {
    open: boolean;
    setOpen: (next: boolean) => void;
    toggle: () => void;
};

import {createContext,useContext,useEffect,useState,lazy,Suspense} from "react";
import {loadNamespaces} from "@/i18n";
import {Busy} from "../shared";
const Palette = createContext<CommandPaletteContextValue|null>(null);
const Dialog = lazy(async ()=>{
  await loadNamespaces(["commandPalette"]);
  return {default:(await import("./command-palette-dialog")).CommandPaletteDialog};
});
export function useCommandPalette() {
  const ctx = useContext(Palette);
  if (!ctx) throw new Error("Missing CommandPaletteProvider");
  return ctx;
}
export function CommandPaletteProvider({children}:{children:ReactNode}) {
  const [open,setOpen] = useState(false);
  const toggle = ()=>setOpen(value=>!value);
  useEffect(()=>{
    const key = (e:KeyboardEvent)=>{
      if ((e.metaKey || e.ctrlKey) && e.key.toLowerCase()==="k") {e.preventDefault();toggle();}
    };
    window.addEventListener("keydown",key);
    return ()=>window.removeEventListener("keydown",key);
  },[]);
  return <Palette.Provider value={{open,setOpen,toggle}}>{children}</Palette.Provider>;
}
export function CommandPaletteRoot() {
  const {open,setOpen} = useCommandPalette();
  return open ? <Suspense fallback={<Busy/>}><Dialog open={open} onOpenChange={setOpen}/></Suspense> : null;
}
