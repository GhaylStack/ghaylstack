import { useState } from "react"
import { Link, useLocation } from "react-router-dom"
import { ChevronDown, PanelLeftClose, PanelLeftOpen } from "lucide-react"
import { useAuth } from "@/auth/use-auth"
import { BrandMark } from "@/components/brand-mark"
import { Button } from "@/components/ui/button"
import { useLabels } from "@/lib/text"
import { filterNavSpec, findSectionForPath, isNavItemActive, sections, topNavBottom,
  topNavTop, type NavSection, type NavSpec } from "./nav-items"

const key = "GhaylStack.admin.sidebar.collapsed"
function storedState() {
  try {
    return ["1", "true"].includes(localStorage.getItem(key) || "")
  } catch {
    return false
  }
}

type Props = {
  collapsed: boolean, openSection: string | null, setOpenSection: React.Dispatch<React.SetStateAction<string | null>>,
  visibleSections: NavSection[], onNavigate?: () => void,
}

export function SidebarNavBody({ collapsed, openSection, setOpenSection, visibleSections, onNavigate }: Props) {
  const text = useLabels("nav")
  const common = useLabels()
  const { pathname } = useLocation()
  function item({ icon: Icon, ...entry }: NavSpec) {
    const active = isNavItemActive({ icon: Icon, ...entry }, pathname)
    return <Link key={entry.to} to={entry.to} title={text(entry.label)} onClick={onNavigate}
      aria-label={text(entry.label)} aria-current={active ? "page" : undefined}>
      <Icon size={18} />{!collapsed && text(entry.label)}
    </Link>
  }
  return <nav aria-label={common("shell.primaryNav")} className="rail-nav">
    {topNavTop.map(item)}
    {visibleSections.map(section => <div className="nav-section" key={section.id}>
      {!collapsed && <button type="button" aria-expanded={openSection === section.id}
        onClick={() => setOpenSection(openSection === section.id ? null : section.id)}>
        {text(section.caption)}<ChevronDown size={15} />
      </button>}
      {(collapsed || openSection === section.id) && section.items.map(item)}
    </div>)}
    <div className="nav-end">{topNavBottom.map(item)}</div>
  </nav>
}

export function Navigation({ collapsed, onNavigate }: { collapsed: boolean, onNavigate?: () => void }) {
  const { user, permissionsHydrated } = useAuth()
  const { pathname } = useLocation()
  const available = sections.map(section => ({
    ...section, items: filterNavSpec(section.items, permissionsHydrated ? user?.permissions ?? [] : []),
  })).filter(section => section.items.length)
  const initial = findSectionForPath(pathname) ?? available[0]?.id ?? null
  const [open, setOpen] = useState<string | null>(initial)
  return <SidebarNavBody collapsed={collapsed} visibleSections={available} openSection={open}
    setOpenSection={setOpen} onNavigate={onNavigate} />
}

export function Sidebar() {
  const text = useLabels()
  const { pathname } = useLocation()
  const [collapsed, setCollapsed] = useState(storedState)
  function toggle() {
    try { localStorage.setItem(key, collapsed ? "0" : "1") } catch { /* Temporary preference. */ }
    setCollapsed(!collapsed)
  }
  const title = text(collapsed ? "shell.expandSidebar" : "shell.collapseSidebar")
  return <aside aria-label={text("shell.primaryNav")} className="sidebar" data-collapsed={collapsed}>
    <Link className="rail-brand" to="/"><BrandMark /></Link>
    <Navigation key={pathname} collapsed={collapsed} />
    <Button className="collapse" title={title} aria-label={title} variant="ghost" onClick={toggle}>
      {collapsed ? <PanelLeftOpen className="mirror" size={17} /> : <PanelLeftClose className="mirror" size={17} />}
      {!collapsed && title}
    </Button>
  </aside>
}
