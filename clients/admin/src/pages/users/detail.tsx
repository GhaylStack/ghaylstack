import { useState } from "react"
import { Link, useParams } from "react-router-dom"
import { toast } from "sonner"
import { assignUserRoles, getUser, getUserRoles, toggleUserStatus, type UserRoleDto } from "@/api/users"
import { useAuth, useGrants } from "@/auth/use-auth"
import { Failure } from "@/components/controls"
import { Facts, Read } from "@/components/data"
import { FormActions, FormSection, PageHeader } from "@/components/list"
import { UserSessionsCard } from "@/components/sessions/user-sessions-card"
import { Button } from "@/components/ui/button"
import { Badge } from "@/components/ui/badge"
import { Switch } from "@/components/ui/switch"
import { useCommand, useRead } from "@/hooks/operations"
import { IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

function RoleEditor({ id, roles }: { id: string, roles: UserRoleDto[] }) {
  const text = useLabels("users")
  const can = useGrants()
  const { user, refreshPermissions } = useAuth()
  const allowed = can(IdentityPermissions.Users.ManageRoles)
  const [edits, setEdits] = useState<Record<string, boolean>>({})
  const changed = roles.filter(item => Object.hasOwn(edits, item.roleId) && edits[item.roleId] !== item.enabled)
  const save = useCommand(() => assignUserRoles(id, roles.map(row => ({
    ...row, enabled: edits[row.roleId] ?? row.enabled,
  }))), ["user-roles", "users"], () => {
    toast.success(text("detail.roles.updated"))
    setEdits({})
    if (id === user?.id) void refreshPermissions()
  })
  return <FormSection title={text("detail.roles.title")} description={allowed && text("detail.roles.hint")}>
    {!roles.length && <p>{text("detail.roles.none")}</p>}
    {roles.map(role => <div className="row" key={role.roleId}>
      <div className="grow">
        <strong>{role.roleName || text("detail.roles.untitled")}</strong>
        <p>{role.description}</p>
      </div>
      {changed.includes(role) && <Badge variant="warning">{text("detail.roles.modified")}</Badge>}
      <Switch checked={edits[role.roleId] ?? role.enabled} disabled={!allowed || save.isPending}
        aria-label={text("detail.roles.toggle", { label: role.roleName })}
        onCheckedChange={enabled => setEdits({ ...edits, [role.roleId]: enabled })} />
    </div>)}
    {save.error && <Failure error={save.error} label={text("detail.roles.updateFailed")} />}
    {allowed && roles.length > 0 && <FormActions>
      {!!changed.length && <small>{text("detail.roles.pending", { count: changed.length })}</small>}
      <Button variant="outline" disabled={!changed.length || save.isPending} onClick={() => setEdits({})}>{text("detail.roles.discard")}</Button>
      <Button disabled={!changed.length || save.isPending} onClick={() => save.mutate()}>{text("detail.roles.saveChanges")}</Button>
    </FormActions>}
  </FormSection>
}

export function UserDetailPage() {
  const { id = "" } = useParams()
  const text = useLabels("users")
  const can = useGrants()
  const profile = useRead("user", id, () => getUser(id))
  const allowed = can(IdentityPermissions.Users.View)
  const roles = useRead("user-roles", id, () => getUserRoles(id), { enabled: allowed && !!profile.data })
  const toggle = useCommand(async (isActive: boolean) => {
    await toggleUserStatus(id, isActive)
    return isActive
  }, ["user", "users"], enabled => toast.success(text(enabled ? "detail.toast.activated" : "detail.toast.deactivated")))
  return <>
    <Link to="/users">{text("detail.back")}</Link>
    <Read query={profile} loading={text("detail.loading")} failure={text("loadError")}>
      {user => <>
        <PageHeader crumbs={[]} title={[user.firstName, user.lastName].filter(Boolean).join(" ") || user.userName || text("unnamed")}
          description={user.email || text("noEmailOnFile")}
          badge={<Badge variant={user.isActive ? "success" : "muted"}>{text(user.isActive ? "detail.badge.active" : "detail.badge.disabled")}</Badge>}
          actions={can(IdentityPermissions.Users.Update) && <Button variant={user.isActive ? "destructive" : "default"}
            disabled={toggle.isPending} onClick={() => toggle.mutate(!user.isActive)}>
            {text(user.isActive ? "detail.toggle.deactivate" : "detail.toggle.activate")}
          </Button>} />
        {toggle.error && <Failure error={toggle.error} label={text("detail.toast.statusFailed")} />}
        <FormSection title={text("detail.identityCard.title")} description={text("detail.identityCard.description")}>
          <Facts rows={[
            [text("detail.row.userId"), <code dir="ltr">{id}</code>], [text("detail.row.username"), user.userName],
            [text("detail.row.email"), <bdi>{user.email || "—"}</bdi>],
            [text("detail.row.phone"), <bdi dir="ltr">{user.phoneNumber || "—"}</bdi>],
            [text("detail.row.emailConfirmed"), text(user.emailConfirmed ? "detail.status.yes" : "detail.status.pendingConfirmation")],
          ]} />
        </FormSection>
        {allowed && <Read query={roles}>{rows => <RoleEditor key={id} id={id} roles={rows} />}</Read>}
        <UserSessionsCard userId={id} />
      </>}
    </Read>
  </>
}
