import { useState } from "react"
import { toast } from "sonner"
import { createPlan, updatePlan, type BillingPlanDto } from "@/api/billing"
import { useGrants } from "@/auth/use-auth"
import { Editor, Entry, type DialogState } from "@/components/controls"
import { Field } from "@/components/list"
import { Select } from "@/components/ui/select"
import { useCommand } from "@/hooks/operations"
import { BillingPermissions } from "@/lib/permissions"
import { currencyStep, defaultCurrency } from "@/lib/regional"
import { useLabels } from "@/lib/text"

type Props = DialogState & { plan?: BillingPlanDto }
const resources = { ApiCalls: "apiCalls", StorageBytes: "storageBytes", Users: "users", ActiveFeatureFlags: "featureFlags" }

export function PlanFormDialog(props: Props) {
  const can = useGrants()
  return <>{props.open && can(BillingPermissions.Manage) && <PlanForm key={props.plan?.id} {...props} />}</>
}

function PlanForm({ plan, ...props }: Props) {
  const text = useLabels("billing")
  const [key, setKey] = useState(plan?.key ?? "")
  const [name, setName] = useState(plan?.name ?? "")
  const [currency, setCurrency] = useState(plan?.currency ?? defaultCurrency())
  const [interval, setIntervalValue] = useState(plan?.interval ?? "Monthly")
  const [monthly, setMonthly] = useState(String(plan?.monthlyBasePrice ?? ""))
  const [annual, setAnnual] = useState(String(plan?.annualPrice ?? ""))
  const [rates, setRates] = useState<Record<string, string>>(() => Object.fromEntries(
    Object.entries(plan?.overageRates ?? {}).map(([name, amount]) => [name, String(amount ?? "")]),
  ))
  const priceError = (value?: string) =>
    value && (!Number.isFinite(Number(value)) || Number(value) < 0) ? text("planForm.validation.nonNegative") : undefined
  const validKey = /^[a-z0-9]+(-[a-z0-9]+)*$/.test(key)
  const yearly = interval === "Yearly"
  const valid = (plan || validKey) && !!name.trim() && /^[A-Z]{3}$/.test(currency) && !!monthly &&
    [monthly, yearly ? annual : "", ...Object.values(rates)].every(value => !priceError(value))

  const save = useCommand(() => {
    const entries = Object.entries(rates).filter(([, value]) => value !== "")
    const fields = {
      name: name.trim(), monthlyBasePrice: Number(monthly), interval, annualPrice: yearly && annual ? Number(annual) : null,
      overageRates: entries.length ? Object.fromEntries(entries.map(([resource, value]) => [resource, Number(value)])) : null,
    }
    return plan ? updatePlan({ ...fields, planId: plan.id }) : createPlan({ ...fields, key, currency })
  }, ["plans"], () => {
    toast.success(text(plan ? "planForm.toast.updated" : "planForm.toast.created", { name: name.trim() }))
    props.onOpenChange(false)
  })
  return <Editor {...props} size="lg" title={text(plan ? "planForm.editTitle" : "planForm.newTitle")}
    description={text(plan ? "planForm.editDescription" : "planForm.newDescription")}
    action={text(plan ? "planForm.saveChanges" : "planForm.createPlan")} pending={save.isPending} disabled={!valid}
    error={save.error} onSubmit={() => save.mutate()}>
    <header><h3>{text("planForm.section.details.title")}</h3><p>{text("planForm.section.details.description")}</p></header>
    <div className="two-col">
      <Entry id="plan-key" label={text("planForm.field.key")} hint={text("planForm.field.keyHint")} dir="ltr"
        value={key} onChange={e => setKey(e.target.value.toLowerCase())} required disabled={!!plan}
        error={key && !validKey && !plan ? text("planForm.field.keyError") : undefined} />
      <Entry id="plan-name" label={text("planForm.field.name")} value={name} required onChange={e => setName(e.target.value)} />
      <Entry id="plan-currency" label={text("planForm.field.currency")} hint={text("planForm.field.currencyHint")} dir="ltr"
        value={currency} onChange={e => setCurrency(e.target.value.toUpperCase())} maxLength={3} required disabled={!!plan} />
      <Field id="plan-interval" label={text("planForm.field.interval")}>
        <Select<string> id="plan-interval" value={interval} onChange={setIntervalValue}
          label={text("planForm.field.interval")} options={[
            { value: "Monthly", label: text("planForm.interval.monthly") },
            { value: "Yearly", label: text("planForm.interval.yearly") },
          ]} />
      </Field>
      <Entry id="plan-price" label={text("planForm.field.monthlyBasePrice")} hint={text("planForm.field.monthlyBasePriceHint")}
        value={monthly} error={priceError(monthly)} type="number" min={0} step={currencyStep(currency)} required onChange={e => setMonthly(e.target.value)} />
      {yearly && <Entry id="plan-annual" label={text("planForm.field.annualPrice")} hint={text("planForm.field.annualPriceHint")}
        value={annual} error={priceError(annual)} type="number" min={0} step={currencyStep(currency)} onChange={e => setAnnual(e.target.value)} />}
    </div>
    <header><h3>{text("planForm.section.overage.title")}</h3><p>{text("planForm.section.overage.description")}</p></header>
    <div className="two-col">
      {Object.entries(resources).map(([name, label]) => <Entry key={name} label={text("planForm.overage." + label)}
        type="number" min={0} step="any" error={priceError(rates[name])} value={rates[name] ?? ""} onChange={e => setRates({ ...rates, [name]: e.target.value })} />)}
    </div>
  </Editor>
}
