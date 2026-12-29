import { useState } from "react"
import { toast } from "sonner"
import { searchUsers, type UserDto } from "@/api/users"
import { startImpersonation } from "@/api/impersonation"
import { useGrants } from "@/auth/use-auth"
import { Read, Pager } from "@/components/data"
import { Dialog, DialogBody, DialogContent, DialogHeader, DialogDescription, DialogTitle } from "@/components/ui/dialog"
import { Button } from "@/components/ui/button"
import { Failure } from "@/components/controls"
import { FormActions } from "@/components/list"
import { env } from "@/env"
import { useCommand, useRead } from "@/hooks/operations"
import { IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

type Props = {
    open: boolean;
    onOpenChange: (open: boolean) => void;
    tenantId: string;
    tenantName?: string;
    prefillUser?: Pick<UserDto, "id" | "userName" | "email">;
};

function UserSearch({ tenantId, select }: { tenantId: string, select: (user: UserDto) => void }) {
  const text = useLabels("impersonation")
  const [search, setSearch] = useState("")
  const [pageNumber, move] = useState(1)
  const filters = { search, tenantId, isActive: true, pageNumber }
  const can = useGrants()
  const allowed = can(IdentityPermissions.Users.View)
  const users = useRead("targets", filters, () => searchUsers(filters), { enabled: allowed })
  if (!allowed) return <p role="alert">{text("dialog.pick.loadError")}</p>
  return <>
    <input type="search" aria-label={text("dialog.pick.searchAria")} placeholder={text("dialog.pick.searchPlaceholder")}
      value={search} onChange={e => { setSearch(e.target.value); move(1) }} />
    <Read query={users} loading={text("dialog.pick.loading")} failure={text("dialog.pick.loadError")}>
      {page => <>
        {!page.items.length && <p>{text("dialog.pick.noMatch")}</p>}
        {page.items.map(user => <Button key={user.id} variant="outline" disabled={user.isActive === false} onClick={() => select(user)}>
          {[user.firstName, user.lastName].filter(Boolean).join(" ") || user.userName || text("dialog.pick.unnamed")}
          <bdi>{user.email}</bdi>
        </Button>)}
        {page.totalPages > 1 && <Pager result={page} move={move} />}
      </>}
    </Read>
  </>
}

function SessionForm({ open, onOpenChange, tenantId, tenantName, prefillUser }: Props) {
  const text = useLabels("impersonation")
  const [target, select] = useState(prefillUser)
  const can = useGrants()
  const [reason, setReason] = useState("")
  const [minutes, setMinutes] = useState(15)
  const ready = !!target && reason.trim().length >= 4 && reason.trim().length <= 500
  const start = useCommand(() => startImpersonation({
    targetUserId: target!.id, targetTenantId: tenantId, reason: reason.trim(), durationMinutes: minutes,
  }), ["grants"], result => {
    const parameters = new URLSearchParams({
      token: result.accessToken, tenant: result.impersonatedTenantId || tenantId,
      expiresAt: result.accessTokenExpiresAt, locale: document.documentElement.lang,
    })
    window.open(env.dashboardUrl + "/#impersonate?" + parameters.toString(), "_blank", "noopener,noreferrer")
    toast.success(text("dialog.toast.started", { minutes }))
    onOpenChange(false)
  })

  return <Dialog open={open} onOpenChange={start.isPending ? undefined : onOpenChange}>
    <DialogContent size="lg" showClose={!start.isPending}>
      <DialogHeader>
        <DialogTitle>{text("dialog.title")}</DialogTitle>
        <DialogDescription>{text("dialog.tenant")} <bdi>{tenantName || tenantId}</bdi> · {text(target ? "dialog.descConfigure" : "dialog.descPick")}</DialogDescription>
      </DialogHeader>
      <DialogBody>
        {!target ? <UserSearch tenantId={tenantId} select={select} /> :
          <form className="stack" onSubmit={e => { e.preventDefault(); if (ready && !start.isPending) start.mutate() }}>
            <div className="inline">
              <strong>{target.userName || target.email || target.id}</strong>
              {can(IdentityPermissions.Users.View) && <Button variant="ghost" size="sm" onClick={() => select(undefined)} disabled={start.isPending}>
                {text("dialog.configure.chooseAnother")}
              </Button>}
            </div>
            <label className="field">{text("dialog.configure.reason")}
              <textarea value={reason} minLength={4} maxLength={500} required onChange={e => setReason(e.target.value)}
                placeholder={text("dialog.configure.reasonPlaceholder")} />
              <small>{text("dialog.configure.reasonHelp")}</small>
            </label>
            <fieldset><legend>{text("dialog.configure.duration")}</legend>
              <div className="inline">{[10, 15, 30].map(value => <label className="inline" key={value}>
                <input type="radio" name="duration" checked={value === minutes} onChange={() => setMinutes(value)} />
                {value} {text("dialog.configure.minutes")}
              </label>)}</div>
            </fieldset>
            <p><strong className="warning">{text("dialog.configure.warningStrong")}</strong>{text("dialog.configure.warningRest")}</p>
            {start.error && <Failure error={start.error} label={text("dialog.toast.failed")} />}
            <FormActions>
              <Button variant="outline" disabled={start.isPending} onClick={() => onOpenChange(false)}>{text("dialog.cancel")}</Button>
              <Button type="submit" disabled={!ready || start.isPending}>{text("dialog.configure.start", { minutes })}</Button>
            </FormActions>
          </form>}
      </DialogBody>
    </DialogContent>
  </Dialog>
}

export function ImpersonateDialog(props: Props) {
  const can = useGrants()
  return <>{props.open && can(IdentityPermissions.Users.Impersonate) && <SessionForm {...props} />}</>
}
