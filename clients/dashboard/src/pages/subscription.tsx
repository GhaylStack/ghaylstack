import { useState } from "react"
import { CreditCard } from "lucide-react"
import { useTranslation } from "react-i18next"
import { Link } from "react-router-dom"
import {
  getMyInvoices,
  getMyStatus,
  getMySubscription,
  getUsageSnapshots,
  type SubscriptionDto,
  type TenantStatusDto,
} from "@/api/billing"
import { InvoicesTable, period, Usage } from "@/components/billing"
import { EntityPageHeader } from "@/components/list"
import { Empty, Panel, Result } from "@/components/shared"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { useData } from "@/hooks/data"
import { formatDate } from "@/lib/list-helpers"
import { statusKey } from "@/lib/status-keys"

const STATUS_REFRESH_MS = 300_000

const planLabels = {
  Active: "plan.status.Active",
  Suspended: "plan.status.Suspended",
  Cancelled: "plan.status.Cancelled",
} as const

const validityLabels = {
  Active: "validity.state.active",
  InGrace: "validity.state.inGrace",
  Expired: "validity.state.expired",
} as const

function DateFact({ label, value }: { label: string; value: string }) {
  return (
    <div className="fact">
      <dt>{label}</dt>
      <dd><bdi>{value}</bdi></dd>
    </div>
  )
}

function Plan({ plan }: { plan: SubscriptionDto }) {
  const { t, i18n } = useTranslation("subscription")
  const key = statusKey(planLabels, plan.status)
  const label = key && i18n.exists(`subscription:${key}`) ? t(key) : plan.status

  return (
    <div className="stack">
      <div className="apart">
        <h3><bdi>{plan.planKey}</bdi></h3>
        <Badge variant={plan.status === "Active" ? "success" : "outline"}>
          <bdi>{label}</bdi>
        </Badge>
      </div>
      <dl className="facts">
        <DateFact label={t("plan.started")} value={formatDate(plan.startUtc)} />
        <DateFact
          label={t("plan.ends")}
          value={plan.endUtc ? formatDate(plan.endUtc) : t("plan.openEnded")}
        />
      </dl>
      <p>{t("plan.changesNote")}</p>
    </div>
  )
}

function Validity({ tenant }: { tenant: TenantStatusDto }) {
  const { t } = useTranslation("subscription")
  const state = tenant.isActive
    ? statusKey(validityLabels, tenant.expiryState) ?? "validity.state.unknown"
    : "validity.inactive"

  return (
    <div className="stack">
      <h3>{t(state)}</h3>
      <dl className="facts">
        <DateFact label={t("validity.validUntil")} value={formatDate(tenant.validUpto)} />
        {tenant.expiryState === "InGrace" && (
          <DateFact label={t("validity.graceEnds")} value={formatDate(tenant.graceEndsUtc)} />
        )}
      </dl>
    </div>
  )
}

export function SubscriptionPage() {
  const { t } = useTranslation("subscription")
  const [month, setMonth] = useState("")
  const plan = useData(["subscription"], () => getMySubscription())
  const validity = useData(
    ["tenant-status"],
    () => getMyStatus(),
    true,
    STATUS_REFRESH_MS,
    STATUS_REFRESH_MS,
  )
  const usage = useData(["usage", month], () => getUsageSnapshots(period(month)))
  const invoices = useData(["invoices", "recent"], () =>
    getMyInvoices({ pageNumber: 1, pageSize: 5 }),
  )

  const missingPlan = <Empty title={t("plan.noneTitle")} body={t("plan.noneBody")} />

  return (
    <div className="stack">
      <EntityPageHeader icon={CreditCard} title={t("title")} description={t("description")} />

      <div className="columns">
        <Panel title={t("plan.title")}>
          <Result query={plan} missing={missingPlan}>
            {(data) => data ? <Plan plan={data} /> : missingPlan}
          </Result>
        </Panel>
        <Panel title={t("validity.title")}>
          <Result query={validity}>
            {(data) => <Validity tenant={data} />}
          </Result>
        </Panel>
      </div>

      <Panel
        title={t("usage.title")}
        body={t("usage.description")}
        action={
          <label className="field">
            {t("invoiceDetail.row.period")}
            <input
              type="month"
              value={month}
              onChange={(event) => setMonth(event.currentTarget.value)}
            />
          </label>
        }
      >
        <Result query={usage}>
          {(rows) => <Usage rows={rows} />}
        </Result>
      </Panel>

      <Panel
        title={t("recent.title")}
        body={t("recent.description")}
        action={
          <Button asChild variant="link">
            <Link to="/invoices">{t("recent.seeAll")}</Link>
          </Button>
        }
      >
        <Result query={invoices}>
          {(data) => <InvoicesTable rows={data.items} />}
        </Result>
      </Panel>
    </div>
  )
}
