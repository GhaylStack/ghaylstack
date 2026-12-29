import { useState } from "react"
import { Link, useParams } from "react-router-dom"
import { RefreshCw } from "lucide-react"
import { listWebhookSubscriptions, listWebhookDeliveries } from "@/api/webhooks"
import { Facts, Grid, Pager, Read } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { FormSection, PageHeader } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { WebhookActions } from "@/components/webhooks/actions"
import { useRead } from "@/hooks/operations"
import { formatDateTime } from "@/lib/format"
import { useOperatorTerms } from "@/lib/operator-terms"
import { useLabels } from "@/lib/text"

async function locate(id: string, signal: AbortSignal) {
  let pageNumber = 1
  while (!signal.aborted) {
    const page = await listWebhookSubscriptions(pageNumber, 25, signal)
    const found = page.items.find(row => row.id === id)
    if (found) return found
    if (!page.hasNext || !page.items.length) return null
    pageNumber++
  }
  signal.throwIfAborted()
  return null
}

function Deliveries({ id }: { id: string }) {
  const text = useLabels("webhooks")
  const term = useOperatorTerms()
  const [pageNumber, move] = useState(1)
  const result = useRead("deliveries", { id, pageNumber }, () => listWebhookDeliveries(id, pageNumber, 25), { refetchInterval: 10000 })
  return <FormSection title={text("detail.deliveries.title")} description={text("detail.deliveries.description")}>
    <Button variant="outline" disabled={result.isFetching} onClick={() => void result.refetch()}>
      <RefreshCw size={15} />{text("detail.deliveries.refresh")}
    </Button>
    <Read query={result} loading={text("detail.deliveries.loadingRow")}>
      {page => <>
        <Grid items={page.items} keyOf={row => row.id} title={text("detail.deliveries.title")}
          columns={[term("event"), text("detail.field.status"), term("attemptedCount"), term("attempted"), term("failure")]}
          empty={<EmptyState title={text("detail.deliveries.empty")} />}
          render={row => [
            <bdi>{row.eventType}</bdi>,
            <><Badge variant={row.success ? "success" : "danger"}>{text(row.success ? "delivery.ok" : "delivery.failed")}</Badge>
              <small>{text("delivery.http", { code: row.httpStatusCode })}</small></>,
            text("detail.deliveries.attempts", { count: row.attemptCount }), formatDateTime(row.attemptedAtUtc), row.errorMessage,
          ]} />
        <Pager result={page} move={move} noun={text("detail.deliveries.noun")} />
      </>}
    </Read>
  </FormSection>
}

export function WebhookDetailPage() {
  const text = useLabels("webhooks")
  const { id = "" } = useParams()
  const subscription = useRead("webhook", id, signal => locate(id, signal))
  return <>
    <Link to="/webhooks">{text("detail.back")}</Link>
    <Read query={subscription} failure={text("detail.loadError")} loading={text("detail.loading")}>
      {item => !item ? <EmptyState title={text("detail.notFound")} /> : <>
        <PageHeader crumbs={[]} title={item.url || text("detail.subscriptionFallback")}
          badge={<Badge variant={item.isActive ? "success" : "muted"}>{text(item.isActive ? "badge.active" : "badge.inactive")}</Badge>}
          actions={<WebhookActions item={item} detail />} />
        <FormSection title={text("detail.endpoint.title")} description={text("detail.endpoint.description")}>
          <Facts rows={[
            [text("detail.field.subscriptionId"), <code>{id}</code>], [text("detail.field.url"), <bdi>{item.url}</bdi>],
            [text("detail.field.created"), formatDateTime(item.createdAtUtc)],
          ]} />
        </FormSection>
        <FormSection title={text("detail.events.title")} description={text("detail.events.description")}>
          <div className="inline">{item.events.length ?
            item.events.map(name => <Badge key={name}><bdi>{name}</bdi></Badge>) : text("detail.events.none")}</div>
        </FormSection>
        <Deliveries id={id} key={id} />
      </>}
    </Read>
  </>
}
