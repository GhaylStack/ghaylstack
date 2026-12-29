import {useState,useEffect} from "react";
import {useTranslation} from "react-i18next";
import {Check,Languages,LogOut,Monitor,Moon,Search,Sun,UserRound,Settings,MessagesSquare,Globe,KeyRound} from "lucide-react";
import {useNavigate} from "react-router-dom";
import {useAuth,useAccess} from "@/auth/use-auth";
import {useData} from "@/hooks/data";
import {getMyProfileWithETag} from "@/api/identity";
import {ChatUnreadBadge} from "../notifications/chat-unread-badge";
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
import {DropdownMenu,DropdownMenuContent,DropdownMenuItem,DropdownMenuLinkItem,DropdownMenuTrigger,DropdownMenuLabel,DropdownMenuSeparator} from "../ui/dropdown-menu";

export function Topbar() {
  const {user,logout} = useAuth();
  const can = useAccess();
  const navigate = useNavigate();
  const profile = useData(["profile"],getMyProfileWithETag);
  const {t,i18n} = useTranslation();
  const {mode,setMode} = useTheme();
  const {setOpen} = useCommandPalette();
  const {status,eventCount} = useSseStatus();
  const [confirm,setConfirm] = useState(false);
  const label = user?.name || user?.email || t("unknownUser");
  const languages = SUPPORTED.map(code=>
    <DropdownMenuItem key={code} onSelect={event=>{event.preventDefault();void chooseLanguage(code);}}>
      <Globe/><span lang={code}>{t(code==="ar-OM"?"language.arOM":"language.enUS")}</span>
      {i18n.language===code && <Check className="push"/>}
    </DropdownMenuItem>);
  const themes = (["system","light","dark"] as const).map(value=>{
    const Icon = value==="system"?Monitor:value==="light"?Sun:Moon;
    return <DropdownMenuItem key={value} onSelect={event=>{event.preventDefault();setMode(value);}}>
      <Icon/><span>{t("theme."+value)}</span>{mode===value && <Check className="push"/>}
    </DropdownMenuItem>;
  });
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
        <DropdownMenuContent>{languages}</DropdownMenuContent></DropdownMenu>
      <DropdownMenu><DropdownMenuTrigger className="icon" aria-label={t("theme.title")}>
        {mode==="dark" ? <Moon/> : mode==="system" ? <Monitor/> : <Sun/>}</DropdownMenuTrigger>
        <DropdownMenuContent>{themes}
          <DropdownMenuLinkItem href="/settings/appearance">{t("account.settings")}</DropdownMenuLinkItem>
        </DropdownMenuContent>
      </DropdownMenu>
      {can("Chat.Channels.View") && <button type="button" className="icon counter" aria-label={t("notifications:badge.chat")}
        onClick={()=>void navigate("/chat")}><MessagesSquare/><ChatUnreadBadge/></button>}
      <NotificationBell/>
      <DropdownMenu modal={false}><DropdownMenuTrigger className="identity" aria-label={t("profileMenu.open")}>
        <Avatar name={label} src={profile.data?.profile.imageUrl}/><span className="desktop"><bdi>{label}</bdi><small><bdi>{user?.tenant}</bdi></small></span>
      </DropdownMenuTrigger><DropdownMenuContent className="profile-options">
        <div className="account-label"><bdi>{user?.email || label}</bdi><small><bdi>{user?.tenant}</bdi></small></div>
        <DropdownMenuSeparator className="menu-separator"/>
        <DropdownMenuLabel className="menu-heading">{t("language")}</DropdownMenuLabel>
        {languages}
        <DropdownMenuLabel className="menu-heading">{t("theme.title")}</DropdownMenuLabel>
        {themes}
        <DropdownMenuSeparator className="menu-separator"/>
        <DropdownMenuLabel className="menu-heading">{t("account.title")}</DropdownMenuLabel>
        <DropdownMenuLinkItem href="/settings/profile"><UserRound/>{t("account.profile")}</DropdownMenuLinkItem>
        <DropdownMenuLinkItem href="/settings"><Settings/>{t("account.settings")}</DropdownMenuLinkItem>
        <DropdownMenuLinkItem href="/settings/api-keys"><KeyRound/>{t("account.apiKeys")}</DropdownMenuLinkItem>
        <DropdownMenuItem destructive onSelect={()=>setConfirm(true)}><LogOut/>{t("account.signOut")}</DropdownMenuItem>
      </DropdownMenuContent></DropdownMenu>
    </div>
    {confirm && <Confirm title={t("signOut.title")} label={t("signOut.confirm")} close={()=>setConfirm(false)} act={logout}>
      <p>{t("signOut.description")}</p></Confirm>}
  </header>;
}
