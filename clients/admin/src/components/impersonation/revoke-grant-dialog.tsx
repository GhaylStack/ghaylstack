import { useState } from "react"
import { toast } from "sonner"
import { revokeImpersonationGrant, type ImpersonationGrantDto } from "@/api/impersonation-grants"
import { useGrants } from "@/auth/use-auth"
import { Editor } from "@/components/controls"
import { Facts } from "@/components/data"
import { useCommand } from "@/hooks/operations"
import { formatDateTime } from "@/lib/format"
import { IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

type Props = {
    grant: ImpersonationGrantDto | null;
    onOpenChange: (open: boolean) => void;
    onRevoked?: (updated: ImpersonationGrantDto) => void;
};

export function RevokeGrantDialog(props: Props) {
  const can = useGrants()
  return <>{props.grant?.status === "Active" && can(IdentityPermissions.Impersonation.Revoke)
    && <RevokeForm {...props} grant={props.grant} />}</>
}

function RevokeForm({ grant, onOpenChange, onRevoked }: Props & { grant: ImpersonationGrantDto }) {
  const text = useLabels("impersonation")
  const [reason, setReason] = useState("")
  const revoke = useCommand(() => revokeImpersonationGrant(grant.id, reason), ["grants"], result => {
    toast.success(text("revokeDialog.toast.revoked"))
    onRevoked?.(result)
    onOpenChange(false)
  })
  return <Editor open onOpenChange={onOpenChange} title={text("revokeDialog.title")}
    description={text("revokeDialog.description")} danger pending={revoke.isPending}
    error={revoke.error} onSubmit={() => revoke.mutate()} action={text("revokeDialog.revokeNow")}>
    <Facts rows={[
      [text("revokeDialog.summary.startedBy"), grant.actorUserName || grant.actorUserId],
      [text("revokeDialog.summary.impersonating"), grant.impersonatedUserName || grant.impersonatedUserId],
      [text("revokeDialog.summary.reason"), grant.reason],
      [text("revokeDialog.summary.expires"), formatDateTime(grant.expiresAtUtc)],
    ]} />
    <label className="field">{text("revokeDialog.reasonLabel")}
      <textarea value={reason} onChange={e => setReason(e.target.value)} placeholder={text("revokeDialog.reasonPlaceholder")} />
      <small>{text("revokeDialog.reasonHelp")}</small>
    </label>
  </Editor>
}
