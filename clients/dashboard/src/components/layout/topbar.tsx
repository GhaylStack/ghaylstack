import {useState,useEffect} from "react";
import {useTranslation} from "react-i18next";
import {Check,Languages,LogOut,Monitor,Moon,Search,Sun,UserRound,Settings} from "lucide-react";
import {useAuth} from "@/auth/use-auth";
import {chooseLanguage} from "@/auth/locale";
import {SUPPORTED} from "@/i18n";
import {useSseStatus} from "@/sse/sse-context";
import {formatNumber} from "@/lib/list-helpers";
import {useTheme} from "../theme/theme-provider";
import {useCommandPalette} from "../command-palette/command-palette";
import {MobileNavTrigger} from "./mobile-nav";
import {NotificationBell} from "../notifications/notification-bell";
import {RealtimeStatusPill} from "../realtime/realtime-status-pill";
import {Avatar} from "../ui/avatar";
import {Confirm} from "../shared";
import {DropdownMenu,DropdownMenuContent,DropdownMenuItem,DropdownMenuLinkItem,DropdownMenuTrigger} from "../ui/dropdown-menu";

export function Topbar() {
  const {user,logout} = useAuth();
  const {t,i18n} = useTranslation();
  const {mode,setMode} = useTheme();
  const {setOpen} = useCommandPalette();
  const {status,eventCount} = useSseStatus();
  const [confirm,setConfirm] = useState(false);
  const label = user?.name || user?.email || t("unknownUser");
  useEffect(()=>{
    const request = ()=>setConfirm(true);
    window.addEventListener("dashboard:logout",request);
    return ()=>window.removeEventListener("dashboard:logout",request);
  },[]);
  return <header className="topbar">
    <MobileNavTrigger/>
    <button type="button" className="search-trigger" aria-label={t("commandPalette.open")} onClick={()=>setOpen(true)}>
      <Search/><span className="desktop">{t("search")}</span><kbd className="wide">{"⌘ K"}</kbd>
    </button>
    <div className="row wide push">
      <span className={"status-pill "+status}><i className="dot"/>
        {t("presence."+(status==="error" ? "offline":status),{count:eventCount,formatted:formatNumber(eventCount)})}</span>
      <RealtimeStatusPill/>
    </div>
    <div className="row tools">
      <DropdownMenu><DropdownMenuTrigger className="icon" aria-label={t("language")} title={t("language")}><Languages/></DropdownMenuTrigger>
        <DropdownMenuContent>{SUPPORTED.map(code=><DropdownMenuItem key={code} onSelect={()=>void chooseLanguage(code)}>
          <span lang={code}>{t(code==="ar-OM" ? "language.arOM":"language.enUS")}</span>{i18n.language===code && <Check/>}
        </DropdownMenuItem>)}</DropdownMenuContent></DropdownMenu>
      <DropdownMenu><DropdownMenuTrigger className="icon" aria-label={t("theme.title")}>
        {mode==="dark" ? <Moon/> : mode==="system" ? <Monitor/> : <Sun/>}</DropdownMenuTrigger>
        <DropdownMenuContent>{(["system","light","dark"] as const).map(value=>
          <DropdownMenuItem key={value} onSelect={()=>setMode(value)}>{t("theme."+value)}{mode===value && <Check/>}</DropdownMenuItem>)}
          <DropdownMenuLinkItem href="/settings/appearance">{t("account.settings")}</DropdownMenuLinkItem>
        </DropdownMenuContent>
      </DropdownMenu>
      <NotificationBell/>
      <DropdownMenu><DropdownMenuTrigger className="identity" aria-label={t("profileMenu.open")}>
        <Avatar name={label}/><span className="desktop"><bdi>{label}</bdi><small><bdi>{user?.tenant}</bdi></small></span>
      </DropdownMenuTrigger><DropdownMenuContent>
        <div className="account-label"><bdi>{user?.email || label}</bdi><small><bdi>{user?.tenant}</bdi></small></div>
        <DropdownMenuLinkItem href="/settings/profile"><UserRound/>{t("account.profile")}</DropdownMenuLinkItem>
        <DropdownMenuLinkItem href="/settings"><Settings/>{t("account.settings")}</DropdownMenuLinkItem>
        <DropdownMenuItem destructive onSelect={()=>setConfirm(true)}><LogOut/>{t("account.signOut")}</DropdownMenuItem>
      </DropdownMenuContent></DropdownMenu>
    </div>
    {confirm && <Confirm title={t("signOut.title")} label={t("signOut.confirm")} close={()=>setConfirm(false)} act={logout}>
      <p>{t("signOut.description")}</p></Confirm>}
  </header>;
}
