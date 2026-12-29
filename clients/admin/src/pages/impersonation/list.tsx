import { useState } from "react"
import { Fingerprint, RefreshCw } from "lucide-react"
import { listImpersonationGrants, type ImpersonationGrantDto, type ImpersonationGrantStatus } from "@/api/impersonation-grants"
import { useAuth, useGrants } from "@/auth/use-auth"
import { EmptyState } from "@/components/empty-state"
import { Facts, Read } from "@/components/data"
import { ImpersonateDialog } from "@/components/impersonation/impersonate-dialog"
import { RevokeGrantDialog } from "@/components/impersonation/revoke-grant-dialog"
import { EntityPageHeader, FilterBar, StatStrip, Stat } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { useRead } from "@/hooks/operations"
import { formatDateTime } from "@/lib/format"
import { IdentityPermissions } from "@/lib/permissions"
import { IMPERSONATION_STATUS_KEYS, statusKey } from "@/lib/status-keys"
import { useLabels } from "@/lib/text"

const statuses = Object.keys(IMPERSONATION_STATUS_KEYS)
export function ImpersonationListPage() {
  const text = useLabels("impersonation")
  const can = useGrants()
  const { user } = useAuth()
  const [target, open] = useState<ImpersonationGrantDto>()
  const [status, setStatus] = useState<ImpersonationGrantStatus | undefined>("Active")
  const [tenant, setTenant] = useState("")
  const [actor, setActor] = useState("")
  const [selected, revoke] = useState<ImpersonationGrantDto | null>(null)
  const filter = { status, impersonatedTenantId: tenant.trim(), actorUserId: actor.trim() }
  const query = useRead("grants", filter, () => listImpersonationGrants(filter), { refetchInterval: 15000 })
  function label(value: string) {
    const key = statusKey(IMPERSONATION_STATUS_KEYS, value)
    return key ? text(key) : value
  }
  const active = status === "Active"
  return <>
    <EntityPageHeader icon={Fingerprint} title={text("header.title")} description={text("header.description")}
      total={query.data?.length} unit="grant">
      <Button variant="outline" onClick={() => void query.refetch()} disabled={query.isFetching}>
        <RefreshCw size={15} />{text("refresh")}
      </Button>
    </EntityPageHeader>
    <FilterBar>
      <select aria-label={text("allStatuses")} value={status || ""}
        onChange={event => setStatus(event.target.value as ImpersonationGrantStatus || undefined)}>
        <option value="">{text("allStatuses")}</option>
        {statuses.map(value => <option key={value} value={value}>{label(value)}</option>)}
      </select>
      <input aria-label={text("dialog.tenant")} placeholder={text("dialog.tenant")} value={tenant} onChange={e => setTenant(e.target.value)} />
      <input aria-label={text("detail.actor")} placeholder={text("detail.actor")} value={actor} onChange={e => setActor(e.target.value)} />
    </FilterBar>
    <Read query={query} loading={text("loading")} failure={text("loadError")}>
      {rows => <>
        <StatStrip>{statuses.map(value => <Stat key={value} label={label(value)}
          value={rows.filter(row => row.status === value).length}
          hint={text("stat." + value.toLowerCase() + "Hint")} />)}</StatStrip>
        {rows.length === 0 && <EmptyState title={text(active ? "empty.noActiveTitle" : "empty.noMatchTitle")}
          description={text(active ? "empty.noActiveDesc" : "empty.noMatchDesc")} />}
        {rows.map(row => <article key={row.id} className="card stack">
          <div className="inline">
            <Badge variant={row.status === "Active" ? "success" : row.status === "Revoked" ? "danger" : "muted"}>{label(row.status)}</Badge>
            <div className="grow">
              <h2><bdi>{row.actorUserName || row.actorUserId}</bdi> → <bdi>{row.impersonatedUserName || row.impersonatedUserId}</bdi></h2>
              <small>{row.actorTenantId} → {row.impersonatedTenantId} · {text("card.window", {
                started: formatDateTime(row.startedAtUtc), expires: formatDateTime(row.expiresAtUtc),
              })}</small>
            </div>
            {row.status === "Active" && row.actorUserId === user?.id && can(IdentityPermissions.Users.Impersonate) &&
              <Button variant="outline" title={text("reopenTitle")} onClick={() => open(row)}>{text("reopen")}</Button>}
            {row.status === "Active" && can(IdentityPermissions.Impersonation.Revoke) &&
              <Button variant="destructive" onClick={() => revoke(row)}>{text("revoke")}</Button>}
          </div>
          <p>{row.reason}</p>
          <details><summary>{text("showDetails")}</summary>
            <Facts rows={[
              [text("detail.actor"), row.actorUserId], [text("detail.impersonated"), row.impersonatedUserId],
              [text("detail.grantId"), row.id], [text("detail.jwtId"), row.jti],
              [text("detail.endedAt"), formatDateTime(row.endedAtUtc)], [text("detail.revokedAt"), formatDateTime(row.revokedAtUtc)],
              [text("detail.revokedBy"), row.revokedByUserName || row.revokedByUserId], [text("detail.revokeReason"), row.revokeReason],
            ]} />
          </details>
        </article>)}
      </>}
    </Read>
    {target && <ImpersonateDialog open onOpenChange={() => open(undefined)} tenantId={target.impersonatedTenantId}
      prefillUser={{ id: target.impersonatedUserId, userName: target.impersonatedUserName }} />}
    <RevokeGrantDialog grant={selected} onOpenChange={() => revoke(null)} />
  </>
}
