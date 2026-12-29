import { type ReactNode } from "react";
type MobileNavContextValue = {
    open: boolean;
    setOpen: (next: boolean) => void;
};

import {createContext,useState,useContext} from "react";
import {useLocation} from "react-router-dom";
import {Menu} from "lucide-react";
import {useTranslation} from "react-i18next";
import {cn} from "@/lib/cn";
import {Dialog,SheetContent,DialogTitle,DialogDescription} from "../ui/dialog";
import {SidebarNavBody} from "./sidebar";
import {findSectionForPath} from "./nav-data";
const Mobile = createContext<MobileNavContextValue|null>(null);
export function useMobileNav() {
  const ctx = useContext(Mobile);
  if (!ctx) throw new Error("Missing MobileNavProvider");
  return ctx;
}
export function MobileNavProvider({children}:{children:ReactNode}) {
  const [open,setOpen] = useState(false);
  return <Mobile.Provider value={{open,setOpen}}>{children}</Mobile.Provider>;
}
export function MobileNavTrigger({className}:{className?:string}) {
  const {open,setOpen} = useMobileNav();
  const {t} = useTranslation();
  return <button id="nav-trigger" type="button" className={cn("icon mobile",className)} aria-expanded={open}
    aria-label={t("nav.openMenu")} onClick={()=>setOpen(true)}><Menu/></button>;
}
export function MobileNavRoot({tenantLogo}:{tenantLogo?:string}) {
  const {open,setOpen} = useMobileNav();
  const {t} = useTranslation();
  const {pathname} = useLocation();
  const [openSection,setOpenSection] = useState(()=>findSectionForPath(pathname));
  return <Dialog open={open} onOpenChange={setOpen}>
    <SheetContent side="start" className="mobile-drawer" onCloseAutoFocus={event=>{
      event.preventDefault();document.getElementById("nav-trigger")?.focus();
    }}>
      <DialogTitle className="brand"><img src={tenantLogo || "/logo-ghaylstack.svg"} alt=""/>{t("brand.dashboard")}</DialogTitle>
      <DialogDescription className="sr-only">{t("nav.primaryDescription")}</DialogDescription>
      <SidebarNavBody collapsed={false} {...{openSection,setOpenSection}} onNavigate={()=>setOpen(false)}/>
    </SheetContent>
  </Dialog>;
}
