import { NavLink, Outlet } from "react-router-dom"
import { ReceiptText } from "lucide-react"
import { EntityPageHeader } from "@/components/list"
import { useLabels } from "@/lib/text"

export function BillingLayout() {
  const text = useLabels("billing")
  return <>
    <EntityPageHeader icon={ReceiptText} title={text("layout.title")} description={text("layout.description")} />
    <nav className="tabs" aria-label={text("layout.sectionsAria")}>
      {["invoices", "plans", "topups"].map(tab => <NavLink key={tab} to={"/billing/" + tab}>{text("layout.tab." + tab)}</NavLink>)}
    </nav>
    <Outlet />
  </>
}
