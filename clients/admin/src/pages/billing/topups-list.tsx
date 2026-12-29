import { useState } from "react"
import { Link, useNavigate } from "react-router-dom"
import { toast } from "sonner"
import { approveTopupRequest, listTopupRequests, rejectTopupRequest, type TopupRequestDto } from "@/api/wallet"
import { useGrants } from "@/auth/use-auth"
import { Amounts } from "@/components/billing/amounts"
import { Editor, Entry } from "@/components/controls"
import { Grid, Pager, Read } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { FilterBar, Stat, StatStrip } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { MoneyAmount } from "@/components/ui/money-amount"
import { useCommand, useRead } from "@/hooks/operations"
import { formatCurrency, formatDateTime } from "@/lib/format"
import { useOperatorTerms } from "@/lib/operator-terms"
import { BillingPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

type Decision = { request: TopupRequestDto, approve: boolean }
const statuses = ["Pending", "Invoiced", "Completed", "Rejected", "Cancelled"]
const invoicePath = (id: string) => "/billing/invoices/" + encodeURIComponent(id)

function Review({ request, approve, close }: Decision & { close: () => void }) {
  const text = useLabels("billing")
  const navigate = useNavigate()
  const [note, setNote] = useState("")
  const update = useCommand(() => approve ? approveTopupRequest(request.id, note) : rejectTopupRequest(request.id, note),
    ["topups", "invoices"], result => {
      if (approve) toast.success(text("topups.toast.invoiceGenerated"), {
        description: text("topups.toast.invoiceGeneratedDesc"),
        action: result ? { label: text("topups.toast.viewInvoice"), onClick: () => navigate(invoicePath(result)) } : undefined,
      })
      else toast.success(text("topups.toast.rejected"))
      close()
    })
  return <Editor open onOpenChange={close} danger={!approve} pending={update.isPending} error={update.error}
    title={text(approve ? "topups.confirm.approveTitle" : "topups.confirm.rejectTitle")}
    description={text(approve ? "topups.confirm.approveBody" : "topups.confirm.rejectBody",
      { amount: formatCurrency(request.amount, request.currency), tenant: request.tenantId })}
    action={text(approve ? "topups.confirm.approveConfirm" : "topups.confirm.rejectConfirm")} onSubmit={() => update.mutate()}>
    <Entry label={text(approve ? "topups.confirm.note" : "topups.confirm.reason")}
      placeholder={text(approve ? "topups.confirm.notePlaceholder" : "topups.confirm.rejectPlaceholder")}
      value={note} onChange={e => setNote(e.target.value)} hint={text("topups.confirm.optional")} />
  </Editor>
}

export function TopupsListPage() {
  const text = useLabels("billing")
  const can = useGrants()
  const term = useOperatorTerms()
  const [pageNumber, move] = useState(1)
  const [tenant, filter] = useState("")
  const [status, select] = useState("")
  const [dialog, open] = useState<Decision>()
  const params = { tenantId: tenant.trim(), status, pageNumber }
  const result = useRead("topups", params, () => listTopupRequests(params))
  const manage = can(BillingPermissions.Manage)
  return <>
    <header><h2>{text("topups.list.title")}</h2><p>{text("topups.filters.description")}</p></header>
    <FilterBar>
      <input placeholder={text("topups.filters.tenantPlaceholder")} aria-label={text("topups.filters.tenant")} value={tenant}
        onChange={e => { filter(e.target.value); move(1) }} />
      <select aria-label={text("topups.filters.status")} value={status} onChange={e => { select(e.target.value); move(1) }}>
        <option value="">{text("status.all")}</option>
        {statuses.map(value => <option key={value} value={value}>{text("status." + value.toLowerCase())}</option>)}
      </select>
    </FilterBar>
    <Read query={result} failure={text("topups.loadError")}>
      {page => <>
        <StatStrip cols={3}>
          <Stat label={text("topups.kpi.pageRequests")} value={page.items.length} hint={text("topups.kpi.totalCount", { count: page.totalCount })} />
          <Stat label={text("topups.kpi.pending")} value={page.items.filter(row => row.status === "Pending").length} hint={text("topups.kpi.pendingHint")} />
          <Stat label={text("topups.kpi.requested")} value={<Amounts rows={page.items} />} hint={text("topups.kpi.thisPage")} />
        </StatStrip>
        <Grid items={page.items} keyOf={row => row.id} title={text("topups.list.title")}
          columns={[text("topups.filters.tenant"), term("amount"), text("topups.filters.status"), term("note"), text("label.created"), term("actions")]}
          empty={<EmptyState title={text("topups.list.empty")} />}
          render={row => [
            <><span>{text("label.tenant")} <bdi>{row.tenantId}</bdi></span><small>{row.requestedBy}</small></>,
            <MoneyAmount amount={row.amount} currency={row.currency} />,
            <Badge variant={row.status === "Pending" ? "warning" : row.status === "Completed" ? "success" :
              row.status === "Rejected" ? "danger" : "muted"}>
              {statuses.includes(row.status) ? text("status." + row.status.toLowerCase()) : row.status}
            </Badge>,
            <>{row.note || "—"}<small>{row.decisionNote}</small></>,
            <>{formatDateTime(row.createdAtUtc)}
              {row.decidedAtUtc && <small>{text("label.decided")} · {formatDateTime(row.decidedAtUtc)}</small>}</>,
            <div className="inline">
              {row.status === "Pending" && manage && <>
                <Button size="sm" onClick={() => open({ request: row, approve: true })}>{text("topups.approve")}</Button>
                <Button size="sm" variant="outline" onClick={() => open({ request: row, approve: false })}>{text("topups.reject")}</Button>
              </>}
              {row.invoiceId && <Link to={invoicePath(row.invoiceId)}>{text("topups.toast.viewInvoice")}</Link>}
            </div>,
          ]} />
        <Pager result={page} move={move} />
      </>}
    </Read>
    {manage && dialog && <Review {...dialog} close={() => open(undefined)} />}
  </>
}
