import { useState } from "react"
import { Plus, Pencil } from "lucide-react"
import { toast } from "sonner"
import { getPlans, planTermPrice, getSubscription, assignSubscription, type BillingPlanDto } from "@/api/billing"
import { useGrants } from "@/auth/use-auth"
import { Amounts } from "@/components/billing/amounts"
import { PlanFormDialog } from "@/components/billing/plan-form-dialog"
import { Editor, Entry, type DialogState } from "@/components/controls"
import { Read } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { Field, Stat, StatStrip } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { MoneyAmount } from "@/components/ui/money-amount"
import { useCommand, useRead } from "@/hooks/operations"
import { BillingPermissions } from "@/lib/permissions"
import { useOperatorTerms } from "@/lib/operator-terms"
import { useLabels } from "@/lib/text"

function Assignment({ plans, ...props }: DialogState & { plans: BillingPlanDto[] }) {
  const text = useLabels("billing")
  const term = useOperatorTerms()
  const [tenant, setTenant] = useState("")
  const [planKey, choose] = useState("")
  const tenantId = tenant.trim()
  const current = useRead("subscription", tenantId, async () => await getSubscription(tenantId) ?? null,
    { enabled: !!tenantId, retry: false })
  const save = useCommand(() => assignSubscription({ tenantId, planKey }), ["subscription", "tenants", "tenant", "invoices"], () => {
    toast.success(term("assigned"))
    props.onOpenChange(false)
  })
  return <Editor {...props} title={term("assign")} description={term("assignHelp")} action={term("assign")}
    disabled={!tenantId || !planKey} pending={save.isPending} error={save.error} onSubmit={() => save.mutate()}>
    <Entry label={text("invoices.filters.tenant")} value={tenant} required onChange={e => setTenant(e.target.value)} />
    {current.data && <p>{term("currentPlan")} · <bdi>{current.data.planKey}</bdi></p>}
    <Field id="subscription-plan" label={text("layout.tab.plans")}>
      <select id="subscription-plan" value={planKey} required onChange={e => choose(e.target.value)}>
        <option value="">—</option>
        {plans.filter(plan => plan.isActive).map(plan => <option value={plan.key} key={plan.id}>{plan.name}</option>)}
      </select>
    </Field>
  </Editor>
}

export function PlansListPage() {
  const can = useGrants()
  const text = useLabels("billing")
  const term = useOperatorTerms()
  const [plan, setPlan] = useState<BillingPlanDto | null>()
  const [assign, setAssign] = useState(false)
  const manage = can(BillingPermissions.Manage)
  const result = useRead("plans", { includeInactive: true }, () => getPlans(true))
  return <>
    <div className="inline">
      <div className="grow"><h2>{text("plans.section.title")}</h2><p>{text("plans.section.description")}</p></div>
      {manage && <>
        <Button variant="outline" disabled={!result.data?.some(item => item.isActive)} onClick={() => setAssign(true)}>{term("assign")}</Button>
        <Button onClick={() => setPlan(null)}><Plus size={16} />{text("plans.newPlan")}</Button>
      </>}
    </div>
    <Read query={result} failure={text("plans.loadError")}>
      {plans => <>
        <StatStrip cols={3}>
          <Stat label={text("plans.stat.plans")} value={plans.length} />
          <Stat label={text("plans.stat.active")} value={plans.filter(p => p.isActive).length}
            hint={text("plans.stat.inactiveCount", { count: plans.filter(p => !p.isActive).length })} />
          <Stat label={text("plans.stat.averageBase")} hint={text("plans.stat.averageHint")}
            value={<Amounts average rows={plans.map(p => ({ currency: p.currency, amount: p.monthlyBasePrice }))} />} />
        </StatStrip>
        {!plans.length && <EmptyState title={text("plans.empty")} />}
        <div className="tiles">{plans.map(item => <article className="card stack" key={item.id}>
          <div className="inline">
            <div className="grow"><h3>{item.name}</h3><code>{item.key}</code></div>
            <Badge variant={item.isActive ? "success" : "muted"}>{text(item.isActive ? "status.active" : "status.inactive")}</Badge>
            {manage && <Button variant="outline" size="icon" aria-label={text("plans.editAria", { name: item.name })} onClick={() => setPlan(item)}>
              <Pencil size={15} />
            </Button>}
          </div>
          <div className="inline">
            <strong><MoneyAmount amount={planTermPrice(item)} currency={item.currency} /></strong>
            <span>{text(item.interval === "Yearly" ? "perYear" : "perMonth")}</span>
          </div>
          <small>{text("plans.meta", { currency: item.currency, overage: Object.keys(item.overageRates ?? {}).length })}</small>
        </article>)}</div>
        {assign && manage && <Assignment open plans={plans} onOpenChange={setAssign} />}
      </>}
    </Read>
    <PlanFormDialog open={plan !== undefined} onOpenChange={() => setPlan(undefined)} plan={plan ?? undefined} />
  </>
}
