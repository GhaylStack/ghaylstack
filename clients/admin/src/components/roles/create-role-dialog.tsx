import { useState } from "react"
import { useNavigate } from "react-router-dom"
import { toast } from "sonner"
import { upsertRole } from "@/api/roles"
import { useGrants } from "@/auth/use-auth"
import { Editor, Entry, type DialogState } from "@/components/controls"
import { useCommand } from "@/hooks/operations"
import { IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

export function CreateRoleDialog(props: DialogState) {
  const can = useGrants()
  return <>{props.open && can(IdentityPermissions.Roles.Create) && <RoleForm {...props} />}</>
}

function RoleForm(props: DialogState) {
  const text = useLabels("roles")
  const navigate = useNavigate()
  const [name, setName] = useState("")
  const [description, describe] = useState("")
  const create = useCommand(() => upsertRole({ id: "", name: name.trim(), description: description.trim() || null }), ["roles"], role => {
    toast.success(text("create.created", { name: name.trim() }))
    props.onOpenChange(false)
    if (role?.id) navigate("/roles/" + encodeURIComponent(role.id))
  })
  return <Editor {...props} title={text("create.title")} description={text("create.description")} action={text("create.submit")}
    invalid={name.trim().length < 2} pending={create.isPending} error={create.error} onSubmit={() => create.mutate()}>
    <Entry label={text("create.field.name")} placeholder={text("create.field.namePlaceholder")} value={name}
      error={name && name.trim().length < 2 ? text("create.validation.min2") : undefined}
      onChange={e => setName(e.target.value)} required minLength={2} maxLength={64} />
    <label className="field">{text("create.field.description")}
      <textarea maxLength={256} value={description} onChange={e => describe(e.target.value)}
        placeholder={text("create.field.descriptionPlaceholder")} />
      <small>{text("create.field.descriptionHint")}</small>
    </label>
  </Editor>
}
