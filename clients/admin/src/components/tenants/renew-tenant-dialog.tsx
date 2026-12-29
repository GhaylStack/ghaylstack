import { useState } from "react"
import { toast } from "sonner"
import { getPlans } from "@/api/billing"
import { renewTenant } from "@/api/tenants"
import { useGrants } from "@/auth/use-auth"
import { Editor, type DialogState } from "@/components/controls"
import { Field } from "@/components/list"
import { useCommand, useRead } from "@/hooks/operations"
import { formatDate } from "@/lib/format"
import { BillingPermissions, MultitenancyPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

type Props = DialogState & { tenantId: string, currentPlanKey?: string | null, validUpto?: string }
export function RenewTenantDialog(props: Props) {
  const can = useGrants()
  return <>{props.open && can(MultitenancyPermissions.Tenants.UpgradeSubscription) && <Renewal {...props} />}</>
}

function Renewal({ tenantId, currentPlanKey, validUpto, ...props }: Props) {
  const text = useLabels("tenants")
  const can = useGrants()
  const [plan, select] = useState("")
  const plans = useRead("plans", { includeInactive: false }, () => getPlans(false), { enabled: can(BillingPermissions.View) })
  const changing = !!plan && plan !== currentPlanKey
  const renew = useCommand(() => renewTenant(tenantId, plan || currentPlanKey || null),
    ["tenants", "tenant", "invoices", "subscription"], result => {
      toast.success(text(result.planChanged ? "renew.toast.planChanged" : "renew.toast.renewed", { plan: result.planKey }),
        { description: text("renew.toast.description", { date: formatDate(result.validUpto) }) })
      props.onOpenChange(false)
    })
  return <Editor {...props} title={text("renew.title")} description={text("renew.description", { date: formatDate(validUpto) })}
    action={text(changing ? "renew.changeAndRenew" : "renew.submit")} onSubmit={() => renew.mutate()}
    pending={renew.isPending} error={renew.error}>
    <Field id="renew-plan" label={text("renew.field.plan")} hint={text(changing ? "renew.field.hintSwitching" : "renew.field.hintRenewing")}>
      <select id="renew-plan" value={plan} onChange={e => select(e.target.value)} disabled={plans.isFetching || !plans.data?.length}>
        <option value="">{currentPlanKey ? text("renew.planCurrent", { name: currentPlanKey }) : text("create.preview.defaultPlan")}</option>
        {plans.data?.filter(p => p.isActive && p.key !== currentPlanKey).map(p => <option key={p.id} value={p.key}>{p.name}</option>)}
      </select>
    </Field>
  </Editor>
}
