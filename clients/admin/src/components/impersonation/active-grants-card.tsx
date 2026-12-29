import { useState } from "react"
import { listImpersonationGrants, type ImpersonationGrantDto } from "@/api/impersonation-grants"
import { useAuth, useGrants } from "@/auth/use-auth"
import { Read } from "@/components/data"
import { FormSection } from "@/components/list"
import { Button } from "@/components/ui/button"
import { useRead } from "@/hooks/operations"
import { formatDateTime } from "@/lib/format"
import { IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"
import { ImpersonateDialog } from "./impersonate-dialog"
import { RevokeGrantDialog } from "./revoke-grant-dialog"

export function ActiveGrantsCard({ tenantId }: { tenantId: string }) {
  const text = useLabels("impersonation")
  const can = useGrants()
  const { user } = useAuth()
  const allowed = can(IdentityPermissions.Impersonation.View)
  const [selected, revoke] = useState<ImpersonationGrantDto | null>(null)
  const [target, renew] = useState<ImpersonationGrantDto>()
  const filters = { status: "Active", impersonatedTenantId: tenantId } as const
  const grants = useRead("grants", filters, () => listImpersonationGrants(filters),
    { enabled: allowed, refetchInterval: 15000 })
  if (!allowed) return null
  return <FormSection title={text("card.title")} description={text("card.description")}>
    <Read query={grants} failure={text("loadError")}>
      {rows => rows.length ? rows.map(row => <article key={row.id} className="row">
        <div className="grow">
          <strong>{row.actorUserName || row.actorUserId} → {row.impersonatedUserName || row.impersonatedUserId}</strong>
          <p>{row.reason}</p>
          <small>{text("card.window", { started: formatDateTime(row.startedAtUtc), expires: formatDateTime(row.expiresAtUtc) })}</small>
        </div>
        {row.status === "Active" && row.actorUserId === user?.id && can(IdentityPermissions.Users.Impersonate) && <Button variant="outline" onClick={() => renew(row)}
          title={text("card.reopenTooltip")}>{text("reopen")}</Button>}
        {can(IdentityPermissions.Impersonation.Revoke) && row.status === "Active" &&
          <Button variant="destructive" onClick={() => revoke(row)}>{text("revoke")}</Button>}
      </article>) : <p>{text("empty.noActiveTitle")}</p>}
    </Read>
    <RevokeGrantDialog grant={selected} onOpenChange={() => revoke(null)} />
    {target && <ImpersonateDialog open onOpenChange={() => renew(undefined)} tenantId={tenantId}
      prefillUser={{ id: target.impersonatedUserId, userName: target.impersonatedUserName }} />}
  </FormSection>
}
