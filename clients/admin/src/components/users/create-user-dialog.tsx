import { useState } from "react"
import { useNavigate } from "react-router-dom"
import { toast } from "sonner"
import { registerUser } from "@/api/users"
import { useGrants } from "@/auth/use-auth"
import { Editor, Entry, type DialogState } from "@/components/controls"
import { useCommand } from "@/hooks/operations"
import { IdentityPermissions } from "@/lib/permissions"
import { normalizePhone, phonePlaceholder, validPhone } from "@/lib/regional"
import { useLabels } from "@/lib/text"

export function CreateUserDialog(props: DialogState) {
  const can = useGrants()
  return <>{props.open && can(IdentityPermissions.Users.Create) && <Registration {...props} />}</>
}

function Registration(props: DialogState) {
  const text = useLabels("users")
  const common = useLabels()
  const navigate = useNavigate()
  const [form, setForm] = useState({ firstName: "", lastName: "", email: "", userName: "", phoneNumber: "", password: "", confirmPassword: "" })
  const validName = /^[A-Za-z][A-Za-z0-9._-]{2,31}$/.test(form.userName)
  const validNumber = validPhone(form.phoneNumber)
  const mismatch = form.password !== form.confirmPassword
  const submit = useCommand(() => registerUser({
    ...form, firstName: form.firstName.trim(), lastName: form.lastName.trim(),
    email: form.email.trim(), phoneNumber: normalizePhone(form.phoneNumber),
  }), ["users"], result => {
    toast.success(text("create.toast.created"), { description: result?.message || text("create.toast.createdFallback") })
    props.onOpenChange(false)
    if (result?.userId) navigate("/users/" + encodeURIComponent(result.userId))
  })

  function field(name: keyof typeof form) {
    return {
      id: "cu-" + name, name, label: text("create.field." + (name === "userName" ? "username" : name === "phoneNumber" ? "phone" : name)),
      required: name !== "phoneNumber",
      value: form[name], onChange: (event: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [name]: event.target.value }),
    }
  }

  return <Editor {...props} title={text("create.title")} description={text("create.description")} size="lg"
    action={text("create.submit")} error={submit.error} pending={submit.isPending} onSubmit={() => submit.mutate()}
    invalid={!form.firstName.trim() || !form.lastName.trim() || !validName || !validNumber || mismatch || form.password.length < 8}>
    <header><h3>{text("create.section.identity.title")}</h3><p>{text("create.section.identity.description")}</p></header>
    <div className="two-col">
      <Entry {...field("firstName")} error={form.firstName && !form.firstName.trim() ? text("create.validation.required") : undefined} maxLength={64} autoComplete="given-name" />
      <Entry {...field("lastName")} error={form.lastName && !form.lastName.trim() ? text("create.validation.required") : undefined} maxLength={64} autoComplete="family-name" />
      <Entry {...field("email")} type="email" autoComplete="email" />
      <Entry {...field("userName")} maxLength={32} autoComplete="off" hint={text("create.field.usernameHint")}
        error={form.userName && !validName ? text("create.validation.username") : undefined} />
    </div>
    <Entry {...field("phoneNumber")} type="tel" dir="ltr" autoComplete="tel" placeholder={phonePlaceholder()}
      hint={common("regional.phoneHint")} error={!validNumber ? common("regional.phoneInvalid") : undefined} />
    <header><h3>{text("create.section.credentials.title")}</h3><p>{text("create.section.credentials.description")}</p></header>
    <div className="two-col">
      <Entry {...field("password")} type="password" minLength={8} autoComplete="new-password" />
      <Entry {...field("confirmPassword")} type="password" autoComplete="new-password"
        error={form.confirmPassword && mismatch ? text("create.validation.mismatch") : undefined} />
    </div>
  </Editor>
}
