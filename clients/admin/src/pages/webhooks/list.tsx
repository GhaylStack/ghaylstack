import { useState } from "react"
import { Link, useNavigate } from "react-router-dom"
import { Plus, RefreshCw, Webhook } from "lucide-react"
import { listWebhookSubscriptions } from "@/api/webhooks"
import { useGrants } from "@/auth/use-auth"
import { Grid, Pager, Read } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { EntityPageHeader } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { WebhookActions } from "@/components/webhooks/actions"
import { CreateWebhookDialog } from "@/components/webhooks/create-webhook-dialog"
import { useRead } from "@/hooks/operations"
import { formatDateTime } from "@/lib/format"
import { useOperatorTerms } from "@/lib/operator-terms"
import { WebhooksPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

export function WebhooksListPage() {
  const text = useLabels("webhooks")
  const term = useOperatorTerms()
  const can = useGrants()
  const navigate = useNavigate()
  const [pageNumber, move] = useState(1)
  const [create, open] = useState(false)
  const result = useRead("webhooks", pageNumber, signal => listWebhookSubscriptions(pageNumber, 50, signal))
  return <>
    <EntityPageHeader icon={Webhook} title={text("list.title")} description={text("list.description")}
      total={result.data?.totalCount} unit="subscription">
      <Button variant="outline" disabled={result.isFetching} onClick={() => void result.refetch()}>
        <RefreshCw size={15} />{text("list.refresh")}
      </Button>
      {can(WebhooksPermissions.Subscriptions.Create) && <Button onClick={() => open(true)}><Plus size={16} />{text("list.newSubscription")}</Button>}
    </EntityPageHeader>
    <Read query={result} loading={text("list.loading")} failure={text("list.loadError")}>
      {page => <>
        <Grid items={page.items} title={text("list.title")} keyOf={item => item.id}
          columns={[text("detail.field.url"), text("detail.events.title"), text("detail.field.status"), term("actions")]}
          empty={<EmptyState title={text("list.empty.title")} description={text("list.empty.description")} />}
          render={item => [
            <><Link to={"/webhooks/" + encodeURIComponent(item.id)}><bdi>{item.url}</bdi></Link>
              <small>{text("list.since", { date: formatDateTime(item.createdAtUtc) })}</small></>,
            <div className="inline">{item.events.map(event => <Badge key={event}><bdi>{event}</bdi></Badge>)}</div>,
            <Badge variant={item.isActive ? "success" : "muted"}>{text(item.isActive ? "badge.active" : "badge.inactive")}</Badge>,
            <WebhookActions item={item} />,
          ]} />
        <Pager result={page} move={move} noun={text("list.noun")} />
      </>}
    </Read>
    <CreateWebhookDialog open={create} onOpenChange={open} onCreated={id => navigate("/webhooks/" + encodeURIComponent(id))} />
  </>
}
