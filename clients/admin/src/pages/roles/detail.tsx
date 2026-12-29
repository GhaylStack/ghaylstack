import { useState } from "react"
import { Link, useNavigate, useParams } from "react-router-dom"
import { toast } from "sonner"
import { deleteRole, getRole, getRoleWithPermissions, updateRolePermissions, upsertRole, type RoleDto } from "@/api/roles"
import { useAuth, useGrants } from "@/auth/use-auth"
import { Entry, Failure } from "@/components/controls"
import { Read } from "@/components/data"
import { FormActions, FormSection, PageHeader } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { useCommand, useRead } from "@/hooks/operations"
import { IdentityPermissions, PERMISSION_CATALOG, ALL_PERMISSION_NAMES } from "@/lib/permissions"
import { useLabels } from "@/lib/text"
import { useOperatorTerms } from "@/lib/operator-terms"

function RoleProfile({ role, locked }: { role: RoleDto, locked: boolean }) {
  const text = useLabels("roles")
  const can = useGrants()
  const [name, setName] = useState(role.name)
  const [description, describe] = useState(role.description || "")
  const disabled = locked || !can(IdentityPermissions.Roles.Update, IdentityPermissions.Roles.Create)
  const dirty = name !== role.name || description !== (role.description ?? "")
  const update = useCommand(() => upsertRole({ id: role.id, name: name.trim(), description: description.trim() || null }),
    ["roles", "role", "role-permissions"], () => toast.success(text("detail.profile.updated")))
  return <FormSection title={text("detail.profile.title")}
    description={text(locked ? "detail.profile.descriptionSystem" : "detail.profile.description")}>
    <form className="stack" onSubmit={event => {
      event.preventDefault()
      if (!disabled && dirty && name.trim().length >= 2) update.mutate()
    }}>
      <Entry label={text("detail.field.name")} value={name} onChange={e => setName(e.target.value)}
        maxLength={64} minLength={2} required disabled={disabled} />
      <label className="field">{text("detail.field.description")}
        <textarea disabled={disabled} maxLength={256} value={description} onChange={e => describe(e.target.value)} />
      </label>
      {update.error && <Failure error={update.error} label={text("detail.profile.updateFailed")} />}
      {!disabled && <FormActions>
        <Button variant="outline" disabled={!dirty || update.isPending}
          onClick={() => { setName(role.name); describe(role.description || "") }}>{text("detail.profile.reset")}</Button>
        <Button type="submit" disabled={!dirty || name.trim().length < 2 || update.isPending}>{text("detail.profile.save")}</Button>
      </FormActions>}
    </form>
  </FormSection>
}

function Grants({ role, locked }: { role: RoleDto, locked: boolean }) {
  const text = useLabels("roles")
  const term = useOperatorTerms()
  const can = useGrants()
  const { refreshPermissions } = useAuth()
  const [selection, setSelection] = useState<Set<string> | null>(null)
  const original = new Set(role.permissions ?? [])
  const selected = selection ?? original
  const editable = !locked && can(IdentityPermissions.Roles.Update)
  const modified = selected.size !== original.size || [...selected].some(name => !original.has(name))
  const known = ALL_PERMISSION_NAMES.filter(name => selected.has(name)).length
  const save = useCommand(() => updateRolePermissions({ roleId: role.id, permissions: [...selected] }),
    ["roles", "role-permissions"], () => {
      toast.success(text("detail.perm.updated"))
      setSelection(null)
      void refreshPermissions()
    })
  function choose(names: readonly string[], grant: boolean) {
    const updated = new Set(selected)
    for (const name of names) {
      if (grant) updated.add(name)
      else updated.delete(name)
    }
    setSelection(updated)
  }
  return <FormSection title={text("detail.perm.title")} description={text("detail.perm.description")}>
    <div className="inline">
      <span className="grow" aria-live="polite">
        {text(modified ? "detail.perm.unsaved" : "detail.perm.allSaved", { granted: known, total: ALL_PERMISSION_NAMES.length })}
      </span>
      {editable && <>
        <Button variant="outline" size="sm" onClick={() => choose(ALL_PERMISSION_NAMES, true)}>{text("detail.perm.selectAll")}</Button>
        <Button variant="outline" size="sm" onClick={() => choose(ALL_PERMISSION_NAMES, false)}>{text("detail.perm.clearAll")}</Button>
      </>}
    </div>
    {PERMISSION_CATALOG.map(group => {
      const names = group.entries.map(entry => entry.name)
      const all = names.every(name => selected.has(name))
      return <section className="stack" key={group.key}>
        <header className="inline">
          <div className="grow"><h3>{text(group.category)}</h3><p>{text(group.blurb)}</p></div>
          {editable && <Button size="sm" variant="ghost" onClick={() => choose(names, !all)}>
            {text(all ? "detail.perm.clearAll" : "detail.perm.selectRemaining")}
          </Button>}
        </header>
        <div className="two-col">{group.entries.map(entry => {
          const label = entry.name.endsWith(".ViewTheme") ? term("viewTheme") :
            entry.name.endsWith(".UpdateTheme") ? term("editTheme") : text(entry.description)
          return <label key={entry.name} className="inline">
            <input type="checkbox" checked={selected.has(entry.name)} disabled={!editable || save.isPending}
              onChange={event => choose([entry.name], event.target.checked)} />
            <span className="grow">
              <span>{label}</span>
              <br /><code dir="ltr" className="muted">{entry.name}</code>
            </span>
            {entry.basic && <Badge>{text("detail.perm.basicBadge")}</Badge>}
            {entry.root && <Badge variant="warning">{text("detail.perm.rootBadge")}</Badge>}
          </label>
        })}</div>
      </section>
    })}
    {save.error && <Failure error={save.error} label={text("detail.perm.updateFailed")} />}
    {editable && <FormActions>
      <Button variant="outline" disabled={!modified || save.isPending} onClick={() => setSelection(null)}>{text("detail.perm.discard")}</Button>
      <Button disabled={!modified || save.isPending} onClick={() => save.mutate()}>{text("detail.perm.save")}</Button>
    </FormActions>}
  </FormSection>
}

function RemoveRole({ role }: { role: RoleDto }) {
  const text = useLabels("roles")
  const navigate = useNavigate()
  const [confirmation, setConfirmation] = useState("")
  const remove = useCommand(() => deleteRole(role.id), ["roles", "role", "role-permissions", "user-roles"], () => {
    toast.success(text("detail.danger.deleted", { name: role.name }))
    navigate("/roles", { replace: true })
  })
  return <FormSection title={text("detail.danger.title")} tone="danger" description={text("detail.danger.description")}>
    <Entry label={[text("detail.danger.confirmPre"), role.name, text("detail.danger.confirmPost")].join(" ")}
      value={confirmation} onChange={e => setConfirmation(e.target.value)} />
    {remove.error && <Failure error={remove.error} />}
    <Button variant="destructive" disabled={remove.isPending || confirmation !== role.name}
      onClick={() => remove.mutate()}>{text("detail.danger.delete")}</Button>
  </FormSection>
}

export function RoleDetailPage() {
  const { id = "" } = useParams()
  const text = useLabels("roles")
  const can = useGrants()
  const view = can(IdentityPermissions.Roles.View)
  const profile = useRead("role-permissions", id, async () => {
    const role = await getRoleWithPermissions(id)
    // The permissions endpoint normally includes the profile. Load the
    // separate record only for deployments returning a grants-only envelope.
    if (role?.name && role.id) return role
    const identity = await getRole(id)
    return { ...identity, permissions: role?.permissions ?? identity.permissions }
  }, { enabled: view })
  return <>
    <Link to="/roles">{text("detail.registry")}</Link>
    <Read query={profile} loading={text("detail.loading")} failure={text("detail.loadError")}>
      {role => {
        const locked = ["admin", "basic"].includes(role.name.trim().toLowerCase())
        return <>
          <PageHeader crumbs={[]} title={role.name} description={role.description || text("detail.descriptionFallback")}
            badge={locked && <Badge variant="info">{text("system")}</Badge>} />
          {locked && <div className="card"><h2>{text("detail.builtin.title")}</h2><p>{role.name}{text("detail.builtin.body")}</p></div>}
          <RoleProfile key={role.id + role.name + role.description} role={role} locked={locked} />
          {view && <Grants key={"grants-" + id} role={role} locked={locked} />}
          {!locked && can(IdentityPermissions.Roles.Delete) && <RemoveRole key={"remove-" + id} role={role} />}
        </>
      }}
    </Read>
  </>
}
