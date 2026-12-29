import { invoiceStatusKey } from "@/api/billing"
import { Badge } from "@/components/ui/badge"
import { useLabels } from "@/lib/text"

export function InvoiceStatus({ status }: { status: string }) {
  const text = useLabels("billing")
  const label = invoiceStatusKey(status)
  return <Badge variant={status === "Issued" ? "warning" : status === "Paid" ? "success" : status === "Void" ? "danger" : "muted"}>
    {label ? text(label) : status}
  </Badge>
}
