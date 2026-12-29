import { useState } from "react"
import { toast } from "sonner"
import { generateInvoices, listInvoices, type ListInvoicesParams } from "@/api/billing"
import { useGrants } from "@/auth/use-auth"
import { Amounts } from "@/components/billing/amounts"
import { InvoiceStatus } from "@/components/billing/invoice-status"
import { Editor, Entry, type DialogState } from "@/components/controls"
import { Grid, Pager, Read, RowAction } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { FilterBar, Stat, StatStrip } from "@/components/list"
import { Button } from "@/components/ui/button"
import { MoneyAmount } from "@/components/ui/money-amount"
import { useCommand, useRead } from "@/hooks/operations"
import { formatDate } from "@/lib/format"
import { useOperatorTerms } from "@/lib/operator-terms"
import { BillingPermissions } from "@/lib/permissions"
import { regionalDayKey } from "@/lib/regional"
import { INVOICE_STATUS_KEYS } from "@/lib/status-keys"
import { useLabels } from "@/lib/text"

function Generate(props: DialogState) {
  const text = useLabels("billing")
  const term = useOperatorTerms()
  const [period, choose] = useState(() => regionalDayKey(new Date()).slice(0, 7))
  const [year, month] = period.split("-").map(Number)
  const generate = useCommand(() => generateInvoices(year, month), ["invoices"], result => {
    toast.success(term("generated") + " · " + result.generated)
    props.onOpenChange(false)
  })
  return <Editor {...props} title={term("generate")} description={term("generateHelp")}
    action={term("generate")} pending={generate.isPending} error={generate.error}
    disabled={!year || !month || month > 12} onSubmit={() => generate.mutate()}>
    <Entry type="month" label={text("label.period")} value={period} onChange={e => choose(e.target.value)} required />
  </Editor>
}

export function InvoicesListPage() {
  const text = useLabels("billing")
  const term = useOperatorTerms()
  const can = useGrants()
  const [open, setOpen] = useState(false)
  const [filters, setFilters] = useState<ListInvoicesParams>({})
  const result = useRead("invoices", filters, () => listInvoices(filters))
  const manage = can(BillingPermissions.Manage)
  function update(values: ListInvoicesParams) { setFilters({ ...filters, pageNumber: 1, ...values }) }
  return <>
    <div className="inline">
      <div className="grow"><h2>{text("invoices.list.title")}</h2></div>
      {manage && <Button onClick={() => setOpen(true)}>{term("generate")}</Button>}
    </div>
    <FilterBar>
      <input aria-label={text("invoices.filters.tenant")} placeholder={text("invoices.filters.tenantPlaceholder")}
        value={filters.tenantId || ""} onChange={e => update({ tenantId: e.target.value })} />
      <select aria-label={text("invoices.filters.status")} value={filters.status ?? ""} onChange={e => update({ status: e.target.value || undefined })}>
        <option value="">{text("status.all")}</option>
        {Object.entries(INVOICE_STATUS_KEYS).map(([key, label]) => <option key={key} value={key}>{text(label)}</option>)}
      </select>
      <input type="number" min={1} max={9999} placeholder={text("invoices.filters.year")} aria-label={text("invoices.filters.year")}
        value={filters.periodYear ?? ""} onChange={e => update({ periodYear: e.target.valueAsNumber || undefined })} />
      <select aria-label={text("invoices.filters.month")} value={filters.periodMonth ?? ""}
        onChange={e => update({ periodMonth: Number(e.target.value) || undefined })}>
        <option value="">{text("invoices.filters.month")}</option>
        {Array.from({ length: 12 }, (_, i) => <option key={i} value={i + 1}>{i + 1}</option>)}
      </select>
      <Button variant="outline" onClick={() => setFilters({})}>{text("invoices.filters.clear")}</Button>
    </FilterBar>
    <Read query={result} loading={text("invoices.list.loading")} failure={text("invoices.loadError")}>
      {page => {
        const amount = (status?: string) => page.items
          .filter(item => status ? item.status === status : item.status !== "Void")
          .map(item => ({ currency: item.currency, amount: item.subtotalAmount }))
        return <>
          <StatStrip>
            <Stat label={text("invoices.kpi.pageInvoices")} value={page.items.length} hint={text("invoices.kpi.totalCount", { count: page.totalCount })} />
            <Stat label={text("invoices.kpi.billed")} value={<Amounts rows={amount()} />} hint={text("invoices.kpi.thisPage")} />
            <Stat label={text("invoices.kpi.outstanding")} value={<Amounts rows={amount("Issued")} />} hint={text("invoices.kpi.outstandingHint")} />
            <Stat label={text("invoices.kpi.paid")} value={<Amounts rows={amount("Paid")} />}
              hint={text("invoices.kpi.paidCount", { count: amount("Paid").length })} />
          </StatStrip>
          <Grid title={text("invoices.list.title")} items={page.items} keyOf={item => item.id}
            columns={[term("invoice"), text("invoices.filters.tenant"), text("label.period"), text("invoices.filters.status"),
              text("label.created"), text("label.due"), term("amount")]}
            empty={<EmptyState title={text("invoices.list.empty")} />}
            render={item => [
              <RowAction to={"/billing/invoices/" + encodeURIComponent(item.id)}><bdi>{item.invoiceNumber}</bdi></RowAction>,
              <bdi>{item.tenantId}</bdi>, <bdi dir="ltr">{item.periodYear}-{String(item.periodMonth).padStart(2, "0")}</bdi>,
              <InvoiceStatus status={item.status} />, formatDate(item.createdAtUtc), formatDate(item.dueAtUtc),
              <MoneyAmount amount={item.subtotalAmount} currency={item.currency} />,
            ]} />
          <Pager result={page} move={pageNumber => update({ pageNumber })} />
        </>
      }}
    </Read>
    {open && manage && <Generate open={open} onOpenChange={setOpen} />}
  </>
}
