import { useState } from "react"
import { Link, useParams } from "react-router-dom"
import { Download } from "lucide-react"
import { toast } from "sonner"
import { getInvoice, downloadInvoicePdf, issueInvoice, markInvoicePaid, voidInvoice, type InvoiceDto } from "@/api/billing"
import { useGrants } from "@/auth/use-auth"
import { InvoiceStatus } from "@/components/billing/invoice-status"
import { Entry, Failure } from "@/components/controls"
import { Facts, Grid, Read } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { FormSection } from "@/components/list"
import { Button } from "@/components/ui/button"
import { MoneyAmount } from "@/components/ui/money-amount"
import { useCommand, useRead } from "@/hooks/operations"
import { formatDate, formatDateTime, formatNumber } from "@/lib/format"
import { useOperatorTerms } from "@/lib/operator-terms"
import { BillingPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

type Action = "issue" | "markPaid" | "void"
function InvoiceDownload({ invoice }: { invoice: InvoiceDto }) {
  const text = useLabels("billing")
  const pdf = useCommand(() => downloadInvoicePdf(invoice.id, invoice.invoiceNumber))
  return <>
    <Button variant="outline" title={text("invoiceDetail.downloadTitle")} disabled={pdf.isPending} onClick={() => pdf.mutate()}>
      <Download size={16} />{text(pdf.isPending ? "invoiceDetail.preparing" : "invoiceDetail.download")}
    </Button>
    {pdf.error && <Failure error={pdf.error} label={text("invoiceDetail.toast.downloadFailedDesc")} />}
  </>
}

function InvoiceActions({ invoice }: { invoice: InvoiceDto }) {
  const text = useLabels("billing")
  const common = useLabels()
  const [date, setDate] = useState("")
  const [reason, setReason] = useState("")
  const submit = useCommand(async (action: Action) => {
    switch (action) {
      case "issue":
        await issueInvoice(invoice.id, date ? new Date(date + "T00:00:00Z").toISOString() : null)
        return "issued"
      case "markPaid":
        await markInvoicePaid(invoice.id)
        return "markedPaid"
      case "void":
        await voidInvoice(invoice.id, reason.trim() || null)
        return "voided"
    }
  }, ["invoice", "invoices", "topups"], result => toast.success(text("invoiceDetail.toast." + result)))

  if (invoice.status !== "Draft" && invoice.status !== "Issued") return null
  const choices: Action[] = [invoice.status === "Draft" ? "issue" : "markPaid", "void"]
  const locked = submit.isPending || submit.isSuccess
  return <>
    <div className="two-col">
      {choices.map(action => {
        const danger = action === "void"
        const prefix = "invoiceDetail." + action + "."
        const notice = "notice-" + action
        return <FormSection key={action} tone={danger ? "danger" : "default"} title={text(prefix + "title")}>
          <div id={notice}>
            <strong>{invoice.invoiceNumber} · <MoneyAmount amount={invoice.subtotalAmount} currency={invoice.currency} /></strong>
            <p className={danger ? "danger" : undefined}>{text(prefix + "description")}</p>
          </div>
          {action === "issue" && <Entry label={text("invoiceDetail.issue.dueDate")} hint={text("invoiceDetail.issue.dueHint")}
            type="date" value={date} onChange={e => setDate(e.target.value)} disabled={locked} />}
          {danger && <Entry label={text("invoiceDetail.void.reason")} hint={text("invoiceDetail.void.reasonHint")}
            placeholder={text("invoiceDetail.void.reasonPlaceholder")} value={reason} onChange={e => setReason(e.target.value)}
            disabled={locked} />}
          <div className="grow" />
          <Button variant={danger ? "destructive" : "default"} aria-describedby={notice} disabled={locked}
            onClick={() => submit.mutate(action)}>
            {submit.isPending && submit.variables === action ? text(prefix + "submitting") :
              common("confirm.confirm") + " · " + text(prefix + "submit")}
          </Button>
        </FormSection>
      })}
    </div>
    {submit.error && <Failure error={submit.error} />}
  </>
}

export function InvoiceDetailPage() {
  const { invoiceId = "" } = useParams()
  const can = useGrants()
  const text = useLabels("billing")
  const term = useOperatorTerms()
  const result = useRead("invoice", invoiceId, () => getInvoice(invoiceId))
  return <>
    <Link to="/billing/invoices">{text("invoiceDetail.back")}</Link>
    <Read query={result} failure={text("invoiceDetail.loadError")}>
      {invoice => <>
        <div className="inline">
          <div className="grow inline"><h2><bdi>{invoice.invoiceNumber}</bdi></h2><InvoiceStatus status={invoice.status} /></div>
          {can(BillingPermissions.Manage) && <InvoiceDownload invoice={invoice} />}
        </div>
        <section className="card stack">
          <Facts rows={[
            [text("label.tenant"), invoice.tenantId],
            [term("purpose"), invoice.purpose === "Subscription" ? text("purpose.subscription") :
              invoice.purpose === "Usage" ? text("purpose.usage") : invoice.purpose],
            [text("label.period"), invoice.periodStartUtc && invoice.periodEndUtc ?
              formatDate(invoice.periodStartUtc) + " — " + formatDate(invoice.periodEndUtc) :
              <bdi dir="ltr">{invoice.periodYear}-{String(invoice.periodMonth).padStart(2, "0")}</bdi>],
            [text("label.subtotal"), <MoneyAmount amount={invoice.subtotalAmount} currency={invoice.currency} />],
            [text("label.created"), formatDateTime(invoice.createdAtUtc)], [text("label.issued"), formatDateTime(invoice.issuedAtUtc)],
            [text("label.due"), formatDateTime(invoice.dueAtUtc)], [text("label.paid"), formatDateTime(invoice.paidAtUtc)],
            [text("label.voided"), formatDateTime(invoice.voidedAtUtc)],
          ]} />
        </section>
        <FormSection title={text("invoiceDetail.lineItems.title")} description={text("invoiceDetail.lineItems.count", { count: invoice.lineItems?.length ?? 0 })}>
          <Grid items={invoice.lineItems ?? []} keyOf={line => line.id} title={text("invoiceDetail.lineItems.title")}
            columns={[term("kind"), term("description"), term("quantity"), term("unitPrice"), term("amount")]}
            empty={<EmptyState title={text("invoiceDetail.lineItems.empty")} />}
            render={line => [
              line.kind === "BaseFee" ? text("kind.baseFee") : line.kind === "Overage" ? text("kind.overage") : term(line.kind),
              line.description, formatNumber(line.quantity), <MoneyAmount amount={line.unitPrice} currency={invoice.currency} />,
              <MoneyAmount amount={line.amount} currency={invoice.currency} />,
            ]} />
        </FormSection>
        {invoice.notes && <FormSection title={text("invoiceDetail.notes")}><p>{invoice.notes}</p></FormSection>}
        {can(BillingPermissions.Manage) && <InvoiceActions key={invoice.id + invoice.status} invoice={invoice} />}
      </>}
    </Read>
  </>
}
