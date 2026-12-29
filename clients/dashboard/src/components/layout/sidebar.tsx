import {useState,type Dispatch,type SetStateAction} from "react";
import {Link,NavLink,useLocation} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {ChevronDown,PanelLeftClose,PanelLeftOpen} from "lucide-react";
import {useAuth} from "@/auth/use-auth";
import {read,write} from "@/lib/storage";
import {BRAND_WORDMARK} from "@/lib/brand-wordmark";
import {ChatUnreadBadge} from "../notifications/chat-unread-badge";
import {visibleItems,visibleSections,topNavTop,topNavBottom,findSectionForPath,type NavSpec} from "./nav-data";
const storage = "GhaylStack.sidebar.collapsed";
export function SidebarNavBody({collapsed,openSection,setOpenSection,onNavigate}:{
  collapsed:boolean;openSection:string|null;setOpenSection:Dispatch<SetStateAction<string|null>>;onNavigate?:()=>void;
}) {
  const {t} = useTranslation();
  const {user} = useAuth();
  const {pathname} = useLocation();
  const permissions = user?.permissions ?? [];
  function item({to,labelKey,icon:Icon}:NavSpec) {
    const label = t(labelKey);
    return <NavLink key={to} to={to} end={to==="/" || (to==="/organizations" && pathname.startsWith("/organizations/types"))}
      onClick={onNavigate} title={collapsed ? label:undefined} aria-label={label} className="nav-item">
      <Icon/>{!collapsed && <span>{label}</span>}{to==="/chat" && <ChatUnreadBadge/>}
    </NavLink>;
  }
  return <nav aria-label={t("nav.primary")} className="nav-body">
    {visibleItems(topNavTop,permissions).map(item)}
    {visibleSections(permissions).map(group=>{
      const open = group.id===openSection;
      const title = t(group.captionKey);
      return <div key={group.id}>
        <button type="button" className="nav-item disclosure" aria-label={title} title={collapsed ? title:undefined}
          aria-expanded={open} onClick={()=>setOpenSection(open ? null:group.id)}>
          <group.icon/>{!collapsed && <><span>{title}</span><ChevronDown className="caret"/></>}</button>
        {open && <div className="nav-group">{group.items.map(item)}</div>}
      </div>;
    })}
    <div className="nav-bottom">{visibleItems(topNavBottom,permissions).map(item)}</div>
  </nav>;
}
export function Sidebar({tenantLogo}:{tenantLogo?:string}) {
  const {t} = useTranslation();
  const {pathname} = useLocation();
  const [collapsed,collapse] = useState(()=>read(storage)==="true");
  const [current,choose] = useState(pathname);
  const [openSection,setOpenSection] = useState(()=>findSectionForPath(pathname));
  if (pathname!==current) {choose(pathname);setOpenSection(findSectionForPath(pathname));}
  return <aside className={collapsed ? "sidebar collapsed":"sidebar"} aria-label={t("nav.primary")}>
    <Link to="/" className="brand" aria-label={t("brand.dashboard")}>
      <img src={tenantLogo || "/logo-ghaylstack.svg"} alt="GhaylStack" referrerPolicy="no-referrer"/>
      {!collapsed && !tenantLogo && <strong dir="ltr">{BRAND_WORDMARK.lead}<span>{BRAND_WORDMARK.accent}</span></strong>}
    </Link>
    <SidebarNavBody {...{collapsed,openSection,setOpenSection}}/>
    <button className="nav-item collapse-control" type="button" aria-label={t(collapsed ? "sidebar.expand":"sidebar.collapse")}
      onClick={()=>{collapse(!collapsed);write(storage,String(!collapsed));}}>
      {collapsed ? <PanelLeftOpen className="mirror"/> : <><PanelLeftClose className="mirror"/>{t("sidebar.collapse")}</>}
    </button>
  </aside>;
}
