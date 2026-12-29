import { useState } from "react"
import { MonitorSmartphone } from "lucide-react"
import { toast } from "sonner"
import { getMySessions, getUserSessions, revokeMySession, revokeAllMySessions,
  adminRevokeUserSession, adminRevokeAllUserSessions } from "@/api/sessions"
import { useGrants } from "@/auth/use-auth"
import { Failure } from "@/components/controls"
import { Read } from "@/components/data"
import { SettingsSection } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { ConfirmDialog } from "@/components/ui/confirm-dialog"
import { useCommand, useRead } from "@/hooks/operations"
import { formatDateTime } from "@/lib/format"
import { IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

export function UserSessionsCard({ userId }: { userId: string }) {
  const can = useGrants()
  return can(IdentityPermissions.Sessions.ViewAll) ? <SessionPanel userId={userId} /> : null
}

export function SessionPanel({ userId }: { userId?: string }) {
  const text = useLabels("sessions")
  const can = useGrants()
  const [selected, setSelected] = useState<string | null>(null)
  const allowed = can(userId ? IdentityPermissions.Sessions.RevokeAll : IdentityPermissions.Sessions.Revoke)
  const sessions = useRead("sessions", { userId }, () => userId ? getUserSessions(userId) : getMySessions())
  const allLabel = text(userId ? "card.revokeAll" : "signOutEverywhere")
  const save = useCommand(async (id: string) => {
    if (id === "*") {
      const response = await (userId ? adminRevokeAllUserSessions(userId) : revokeAllMySessions())
      return response.revokedCount
    }
    await (userId ? adminRevokeUserSession(userId, id) : revokeMySession(id))
    return null
  }, ["sessions"], count => {
    setSelected(null)
    toast.success(count === null ? text("revoked") : text(userId ? "revokedCount" : "revokedOther", { count }))
  })

  return <SettingsSection title={userId ? "\\ " + text("card.title") : text("active.title")} icon={MonitorSmartphone}
    description={text(userId ? "card.description" : "active.description")}>
    <Read query={sessions} loading={text("loading")} failure={text("loadError")}>
      {items => {
        const active = items.filter(entry => entry.isActive)
        const others = active.filter(entry => !entry.isCurrentSession)
        return <>
          <div className="inline">
            <Badge variant="info">{text("card.activeCount", { count: active.length })}</Badge>
            {allowed && others.length > 0 && <Button variant="outline" disabled={save.isPending} onClick={() => setSelected("*")}>{allLabel}</Button>}
          </div>
          {!items.length && <p>{text(userId ? "card.noneOnRecord" : "noneFound")}</p>}
          {!userId && !!others.length && <p>{text("otherActiveWarn", { count: others.length })}</p>}
          {items.map(item => <article className="row" key={item.id}>
            <div className="grow">
              <h3>{text("deviceOn", {
                device: [item.browser, item.browserVersion].filter(Boolean).join(" ") || item.deviceType || text("unknownBrowser"),
                os: [item.operatingSystem, item.osVersion].filter(Boolean).join(" ") || text("unknownOs"),
              })}</h3>
              <small><bdi>{item.ipAddress || text("unknownIp")}</bdi> · {formatDateTime(item.createdAt)}</small>
              <p>{text("lastSeen", { time: formatDateTime(item.lastActivityAt) })} · {text("expires", { date: formatDateTime(item.expiresAt) })}</p>
            </div>
            <Badge variant={item.isActive ? "success" : "muted"}>{text(item.isActive ? "badgeActive" : "badgeRevoked")}</Badge>
            {item.isCurrentSession ? <Badge variant="info">{text("thisDevice")}</Badge> :
              item.isActive && allowed && <Button variant="outline" size="sm" disabled={save.isPending}
                onClick={() => userId ? setSelected(item.id) : save.mutate(item.id)}>{text("revoke")}</Button>}
          </article>)}
        </>
      }}
    </Read>
    {!selected && save.error && <Failure error={save.error} />}
    <ConfirmDialog open={!!selected} onOpenChange={() => { setSelected(null); save.reset() }} destructive
      title={selected === "*" ? allLabel : text("revoke")} description={save.error ? <Failure error={save.error} /> :
        text(userId ? "card.description" : "active.description")}
      confirmLabel={selected === "*" ? allLabel : text("revoke")} pending={save.isPending}
      onConfirm={() => { if (allowed && selected) save.mutate(selected) }} />
  </SettingsSection>
}
