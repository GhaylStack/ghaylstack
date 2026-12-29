import { useState } from "react"
import { useNavigate } from "react-router-dom"
import { toast } from "sonner"
import { deleteWebhookSubscription, testWebhookSubscription, type WebhookSubscriptionDto } from "@/api/webhooks"
import { useGrants } from "@/auth/use-auth"
import { Failure } from "@/components/controls"
import { Button } from "@/components/ui/button"
import { ConfirmDialog } from "@/components/ui/confirm-dialog"
import { useCommand } from "@/hooks/operations"
import { WebhooksPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

export function WebhookActions({ item, detail = false }: { item: WebhookSubscriptionDto, detail?: boolean }) {
  const text = useLabels("webhooks")
  const can = useGrants()
  const navigate = useNavigate()
  const [confirm, open] = useState(false)
  const test = useCommand(() => testWebhookSubscription(item.id), ["deliveries"], result => {
    if (result.success) toast.success(text("toast.testDelivered"), { description: text("toast.testDeliveredDesc") })
    else toast.error(text("toast.testRejected"), { description: text("toast.testFailedDesc") })
  })
  const remove = useCommand(() => deleteWebhookSubscription(item.id), ["webhooks"], () => {
    toast.success(text("toast.deleted"))
    open(false)
    if (detail) navigate("/webhooks", { replace: true })
  })
  return <div className="inline">
    {can(WebhooksPermissions.Subscriptions.Test) && <Button size="sm" variant="outline" disabled={test.isPending}
      onClick={() => test.mutate()}>{text(detail ? "detail.sendTest" : "list.test")}</Button>}
    {test.error && <Failure error={test.error} label={text("toast.testFailed")} />}
    {can(WebhooksPermissions.Subscriptions.Delete) && <>
      <Button size="sm" variant="destructive" aria-label={detail ? text("detail.deleteSubscription") : text("list.deleteAria", { url: item.url })}
        onClick={() => open(true)}>{text("detail.deleteSubscription")}</Button>
      <ConfirmDialog open={confirm} onOpenChange={open} title={text("detail.deleteSubscription")}
        description={remove.error ? <Failure error={remove.error} /> : text("list.confirmDelete", { url: item.url })}
        destructive onConfirm={() => remove.mutate()} pending={remove.isPending} />
    </>}
  </div>
}
