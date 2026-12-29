import {useEffect} from "react";
import {Outlet,useLocation} from "react-router-dom";
import {toast} from "sonner";
import {useTranslation} from "react-i18next";
import {useTenantBranding} from "../theme/use-tenant-branding";
import {CommandPaletteProvider,CommandPaletteRoot} from "../command-palette/command-palette";
import {RealtimeProvider} from "@/realtime/realtime-context";
import {SseProvider} from "@/sse/sse-context";
import {ChatGlobalNotifier} from "../notifications/chat-global-notifier";
import {InactivityGuard} from "../auth/inactivity-guard";
import {Sidebar} from "./sidebar";
import {Topbar} from "./topbar";
import {MobileNavProvider,MobileNavRoot} from "./mobile-nav";
import {ExpiryBanner} from "./expiry-banner";
import {ImpersonationBanner} from "./impersonation-banner";
export function AppShell() {
  const {t} = useTranslation();
  const tenantLogo = useTenantBranding();
  const {pathname} = useLocation();
  useEffect(()=>()=>{toast.dismiss();},[]);
  return <RealtimeProvider><SseProvider><MobileNavProvider><CommandPaletteProvider>
    <a href="#main" className="skip">{t("skipToContent")}</a>
    <div className="workspace">
      <Sidebar tenantLogo={tenantLogo}/>
      <MobileNavRoot key={pathname} tenantLogo={tenantLogo}/>
      <div className="content">
        <Topbar/>
        <ImpersonationBanner/><ExpiryBanner/>
        <main id="main" tabIndex={-1} className="stack screen"><Outlet/></main>
      </div>
    </div>
    <InactivityGuard/><ChatGlobalNotifier/><CommandPaletteRoot/>
  </CommandPaletteProvider></MobileNavProvider></SseProvider></RealtimeProvider>;
}
