import { NavLink, Outlet } from "react-router-dom"
import { Fingerprint, MonitorSmartphone, Palette, UserRound } from "lucide-react"
import { useLabels } from "@/lib/text"
import { PageHeader } from "@/components/list"

const tabs = { profile: UserRound, security: Fingerprint, sessions: MonitorSmartphone, appearance: Palette }
export function SettingsLayout() {
  const text = useLabels("settings")
  return <>
    <PageHeader title={text("title")} crumbs={[]} />
    <nav aria-label={text("sectionsNav")} className="tabs">
      {Object.entries(tabs).map(([key, Icon]) => <NavLink to={"/settings/" + key} key={key} title={text("tab." + key + ".hint")}>
        <Icon size={17} />{text("tab." + key + ".label")}
      </NavLink>)}
    </nav>
    <Outlet />
  </>
}
