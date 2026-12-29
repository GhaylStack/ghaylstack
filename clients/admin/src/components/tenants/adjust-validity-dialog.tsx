import { useState } from "react"
import { toast } from "sonner"
import { adjustTenantValidity } from "@/api/tenants"
import { useGrants } from "@/auth/use-auth"
import { Editor, Entry, type DialogState } from "@/components/controls"
import { useCommand } from "@/hooks/operations"
import { formatDate } from "@/lib/format"
import { MultitenancyPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

type Props = DialogState & { tenantId: string, validUpto?: string }
export function AdjustValidityDialog(props: Props) {
  const can = useGrants()
  return <>{props.open && can(MultitenancyPermissions.Tenants.UpgradeSubscription) && <Adjustment {...props} />}</>
}

function Adjustment({ tenantId, validUpto, ...props }: Props) {
  const text = useLabels("tenants")
  const [date, setDate] = useState(validUpto?.slice(0, 10) || "")
  const update = useCommand(() => adjustTenantValidity(tenantId, date), ["tenant", "tenants"], result => {
    toast.success(text("adjust.toast.title"), { description: text("adjust.toast.description", { date: formatDate(result.validUpto) }) })
    props.onOpenChange(false)
  })
  return <Editor {...props} title={text("adjust.title")} description={text("adjust.description", { date: formatDate(validUpto) })}
    action={text("adjust.submit")} error={update.error} pending={update.isPending} disabled={!date} onSubmit={() => update.mutate()}>
    <Entry type="date" required label={text("adjust.field.validUntil")} value={date}
      onChange={event => setDate(event.target.value)} hint={text("adjust.field.hint")} />
  </Editor>
}
