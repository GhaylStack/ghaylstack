import { useState } from "react"
import { useNavigate } from "react-router-dom"
import { Dices, Eye, EyeOff } from "lucide-react"
import { toast } from "sonner"
import { createTenant } from "@/api/tenants"
import { getPlans } from "@/api/billing"
import { useGrants } from "@/auth/use-auth"
import { Editor, Entry, type DialogState } from "@/components/controls"
import { Field } from "@/components/list"
import { Button } from "@/components/ui/button"
import { Select } from "@/components/ui/select"
import { useCommand, useRead } from "@/hooks/operations"
import { BillingPermissions, MultitenancyPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

function identifier(name: string) {
  return name.toLowerCase().replace(/[^a-z0-9]+/g, "-").slice(0, 64).replace(/^-|-$/g, "")
}

function newPassword() {
  const groups = ["ABCDEFGHJKLMNPQRSTUVWXYZ", "abcdefghijkmnopqrstuvwxyz", "23456789", "!@#$%&*?"]
  const random = crypto.getRandomValues(new Uint32Array(36))
  const choices = Array.from({ length: 18 }, (_, index) => {
    const alphabet = groups[index] ?? groups.join("")
    return alphabet[random[index] % alphabet.length]
  })
  for (let i = choices.length - 1; i > 0; i--) {
    const j = random[18 + i] % (i + 1)
    const temporary = choices[i]
    choices[i] = choices[j]
    choices[j] = temporary
  }
  return choices.join("")
}

export function CreateTenantDialog(props: DialogState) {
  const can = useGrants()
  return <>{props.open && can(MultitenancyPermissions.Tenants.Create) && <Registration {...props} />}</>
}

function Registration(props: DialogState) {
  const text = useLabels("tenants")
  const navigate = useNavigate()
  const can = useGrants()
  const [name, setName] = useState("")
  const [override, setIdentifier] = useState<string>()
  const [adminEmail, setEmail] = useState("")
  const [password, setPassword] = useState("")
  const [visible, reveal] = useState(false)
  const [customIssuer, setIssuer] = useState<string>()
  const [database, setDatabase] = useState("")
  const [selectedPlan, setPlan] = useState<string>()
  const [advanced, expand] = useState(false)
  const id = override ?? identifier(name)
  const issuer = customIssuer ?? id
  const validId = /^[a-z0-9][a-z0-9-]{1,62}[a-z0-9]$/.test(id)
  const invalidId = !validId && !!(id || name || override != null)
  const invalidIssuer = customIssuer != null && issuer.trim().length < 2
  const showAdvanced = advanced || invalidIssuer
  const valid = validId && name.trim().length >= 2 && issuer.trim().length >= 2 && password.length >= 8 && adminEmail.trim().length > 0
  const viewPlans = can(BillingPermissions.View)
  const plans = useRead("plans", { includeInactive: false }, () => getPlans(false), { enabled: viewPlans })
  const active = plans.data?.filter(item => item.isActive) ?? []
  const trial = active.find(item => item.key.toLowerCase() === "trial") ??
    active.find(item => item.monthlyBasePrice === 0 && !item.annualPrice)
  const plan = selectedPlan ?? trial?.key ?? ""
  const available = !plan || active.some(item => item.key === plan)
  const submit = useCommand(() => createTenant({
    id, name: name.trim(), adminEmail: adminEmail.trim(), adminPassword: password, issuer: issuer.trim(),
    connectionString: database.trim() || null, planKey: plan || null,
  }), ["tenants"], result => {
    toast.success(text("create.toast.created", { id: result?.id ?? id }), { description: text("create.toast.createdDescription") })
    props.onOpenChange(false)
    if (result?.id) navigate("/tenants/" + encodeURIComponent(result.id))
  })
  return <Editor {...props} title={text("create.title")} description={text("create.description")} size="lg"
    pending={submit.isPending} error={submit.error} action={text("create.submit")} onSubmit={() => submit.mutate()} invalid={!valid || !available}>
    <div className="two-col">
      <Entry id="ct-name" label={text("create.field.name")} value={name} onChange={e => setName(e.target.value)}
        required minLength={2} maxLength={128} placeholder={text("create.field.namePlaceholder")}
        error={name && name.trim().length < 2 ? text("create.validation.min2") : undefined} />
      <Field id="ct-id" label={text("create.field.identifier")}
        error={invalidId ? text("create.validation.id") : undefined}
        hint={text(validId ? "create.field.identifierValid" : "create.field.identifierHint")}>
        <div className="inline">
          <input id="ct-id" dir="ltr" className="grow" value={id} onChange={e => setIdentifier(e.target.value.toLowerCase())}
            required minLength={3} maxLength={64} readOnly={override === undefined}
            aria-invalid={invalidId} aria-describedby={invalidId ? "ct-id-error" : "ct-id-hint"} />
          <Button variant="outline" onClick={() => setIdentifier(override === undefined ? id : undefined)}>
            {text(override === undefined ? "create.identifier.edit" : "create.identifier.auto")}
          </Button>
        </div>
      </Field>
      <Entry id="ct-email" type="email" label={text("create.field.adminEmail")} autoComplete="off" required
        value={adminEmail} onChange={e => setEmail(e.target.value)} />
      <Field id="ct-plan" label={text("create.field.plan")} hint={text(plans.error ? "create.field.planHintError" : "create.field.planHint")}>
        <Select<string> id="ct-plan" value={plan} onChange={setPlan} disabled={!active.length}
          placeholder={text(plans.isFetching ? "create.plan.loading" : "create.preview.defaultPlan")}
          options={active.map(item => ({ value: item.key, label: item.name }))} />
      </Field>
    </div>
    <Field id="ct-password" label={text("create.field.password")} hint={text("create.field.passwordHint")}
      error={password && password.length < 8 ? text("create.validation.min8") : undefined}>
      <div className="inline">
        <div className="control-wrap grow" data-trailing="true">
          <input id="ct-password" type={visible ? "text" : "password"} value={password} minLength={8} maxLength={128}
            aria-invalid={!!password && password.length < 8}
            aria-describedby={password && password.length < 8 ? "ct-password-error" : "ct-password-hint"}
            required autoComplete="new-password" placeholder={text("create.field.passwordPlaceholder")} onChange={e => setPassword(e.target.value)} />
          <Button size="icon-sm" variant="ghost" aria-label={text(visible ? "create.password.hide" : "create.password.show")}
            onClick={() => reveal(!visible)}>{visible ? <EyeOff size={16} /> : <Eye size={16} />}</Button>
        </div>
        <Button variant="outline" onClick={() => { setPassword(newPassword()); reveal(true) }}>
          <Dices size={16} />{text("create.password.generate")}
        </Button>
      </div>
    </Field>
    <div>
      <Button variant="ghost" aria-expanded={showAdvanced} aria-controls="tenant-advanced"
        onClick={() => invalidIssuer ? document.getElementById("ct-issuer")?.focus() : expand(!advanced)}>
        {text("create.advanced.title")} · {text("create.advanced.subtitle")}
      </Button>
      <div id="tenant-advanced" hidden={!showAdvanced}>
        <fieldset disabled={!showAdvanced} className="stack">
          <Entry id="ct-issuer" label={text("create.field.issuer")} hint={text("create.field.issuerHint")} dir="ltr" required
            value={issuer} onChange={e => setIssuer(e.target.value)} minLength={2} maxLength={256}
            error={invalidIssuer ? text("create.validation.min2") : undefined} />
          <Entry id="ct-connection" type="password" label={text("create.field.connectionString")} value={database} maxLength={2048}
            autoComplete="off" hint={text("create.field.connectionStringHint")} onChange={e => setDatabase(e.target.value)} />
        </fieldset>
      </div>
    </div>
    <div className="card" aria-live="polite">
      <strong>{name || text("create.preview.newTenant")}</strong>
      <p><bdi>{id}</bdi> · {active.find(item => item.key === plan)?.name || text("create.preview.defaultPlan")} · {text("create.preview.activeOnCreation")}</p>
      <small>{text("create.preview.provisioningNote")}</small>
    </div>
  </Editor>
}
