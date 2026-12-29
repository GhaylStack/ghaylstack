import { ArrowUpRight, Building2, CircleDollarSign, ReceiptText, UsersRound } from "lucide-react"
import { Link } from "react-router-dom"
import { useAuth, useGrants } from "@/auth/use-auth"
import { listTenants } from "@/api/tenants"
import { getPlans, listInvoices } from "@/api/billing"
import { KpiTile } from "@/components/kpi-tile"
import { PageHeader, StatStrip, ToneIconTile } from "@/components/list"
import { Failure } from "@/components/controls"
import { useRead } from "@/hooks/operations"
import { formatNumber } from "@/lib/format"
import { BillingPermissions, MultitenancyPermissions, IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

export function DashboardPage() {
  const text = useLabels("dashboard")
  const { user } = useAuth()
  const can = useGrants()
  const tenantsAllowed = can(MultitenancyPermissions.Tenants.View)
  const billingAllowed = can(BillingPermissions.View)
  const tenants = useRead("tenants", "count", () => listTenants({ pageSize: 1 }), { enabled: tenantsAllowed })
  const plans = useRead("plans", { includeInactive: true }, () => getPlans(true), { enabled: billingAllowed })
  const invoices = useRead("invoices", "summary", () => listInvoices({ pageSize: 50 }), { enabled: billingAllowed })
  const firstName = user?.name?.trim().split(/\s+/)[0]
  const number = (n?: number) => n == null ? "—" : formatNumber(n)
  const entries = [
    { key: "tenants", to: "/tenants", icon: Building2, visible: tenantsAllowed },
    { key: "users", to: "/users", icon: UsersRound, visible: can(IdentityPermissions.Users.View) },
    { key: "billing", to: "/billing/plans", icon: CircleDollarSign, visible: billingAllowed },
    { key: "invoices", to: "/billing/invoices", icon: ReceiptText, visible: billingAllowed },
  ].filter(entry => entry.visible)
  return <>
    <PageHeader crumbs={[]} title={text("title") + (firstName ? text("greeting", { name: firstName }) : "")}
      description={text("description")} />
    <StatStrip>
      <KpiTile label={text("stat.tenants")} value={number(tenants.data?.totalCount)} subtitle={text("stat.tenantsHint")} />
      <KpiTile label={text("stat.plans")} value={number(plans.data?.length)}
        subtitle={plans.data && text("stat.plansActive", { count: plans.data.filter(plan => plan.isActive).length })} />
      <KpiTile label={text("stat.invoices")} value={number(invoices.data?.totalCount)}
        subtitle={invoices.data ? text("stat.invoicesHint", { count: invoices.data.totalCount })
          : invoices.isFetching && text("stat.invoicesLoading")} />
      <KpiTile label={text("stat.outstanding")} value={number(invoices.data?.items.filter(item => item.status === "Issued").length)}
        subtitle={<>{text("stat.outstandingHint")}{invoices.data?.hasNext && <bdi> · 1–50</bdi>}</>} />
    </StatStrip>
    {[tenants, plans, invoices].map((result, i) => result.error && <Failure key={i} error={result.error} retry={() => void result.refetch()} />)}
    {entries.length > 0 && <section className="stack">
      <h2>{text("entryPoints")}</h2>
      <div className="tiles">
        {entries.map(entry => <Link key={entry.key} to={entry.to} className="card interactive inline">
          <ToneIconTile icon={entry.icon} />
          <div className="grow">
            <h3>{text("pivot." + entry.key + ".title")}</h3><p>{text("pivot." + entry.key + ".description")}</p>
          </div>
          <ArrowUpRight size={18} className="mirror" />
        </Link>)}
      </div>
    </section>}
  </>
}
