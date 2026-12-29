import { Copy } from "lucide-react"
import { toast } from "sonner"
import { getAudit } from "@/api/audits"
import { Facts, Read } from "@/components/data"
import { Button } from "@/components/ui/button"
import { DialogDescription, DialogHeader, DialogTitle, Sheet, SheetContent } from "@/components/ui/dialog"
import { useRead } from "@/hooks/operations"
import { formatDateTime } from "@/lib/format"
import { useOperatorTerms } from "@/lib/operator-terms"
import { useLabels } from "@/lib/text"

export interface AuditDetailSheetProps {
    auditId: string | null | undefined;
    onClose: () => void;
}

function Detail({ id, onClose }: { id: string, onClose: () => void }) {
  const text = useLabels("audits")
  const term = useOperatorTerms()
  const query = useRead("audit", id, () => getAudit(id))
  return <>
    <DialogHeader>
      <DialogTitle>{query.data ? text("detail.eventTitle", { type: term(query.data.eventType) }) : text("detail.eventFallback")}</DialogTitle>
      <DialogDescription>{query.data ? formatDateTime(query.data.occurredAtUtc) : text("detail.loadingTs")}</DialogDescription>
    </DialogHeader>
    <Read query={query} loading={text("detail.loadingRow")} failure={text("detail.loadError")}>
      {event => {
        const payload = typeof event.payload === "string" ? event.payload : JSON.stringify(event.payload, null, 2) ?? "—"
        return <div className="stack">
          <h3>{text("detail.context")}</h3>
          <Facts rows={[
            [term("event"), term(event.eventType)], [term("severity"), term(event.severity)],
            [text("detail.tile.occurredAt"), formatDateTime(event.occurredAtUtc)],
            [text("detail.tile.receivedAt"), formatDateTime(event.receivedAtUtc)],
            [text("detail.tile.tenant"), event.tenantId], [text("detail.tile.user"), event.userName || event.userId],
            [text("detail.tile.source"), event.source], [text("detail.tile.tags"), String(event.tags ?? "—")],
          ]} />
          <h3>{text("detail.correlation")}</h3>
          <div className="rows">{(["correlationId", "traceId", "requestId", "spanId"] as const).map(key => {
            const label = text("detail.field." + key)
            const value = event[key]
            return <div className="row" key={key}>
              <div className="grow">
                <strong>{label}</strong>
                <div><code dir="ltr">{value || "—"}</code></div>
              </div>
              {value && <Button size="sm" variant="outline" aria-label={text("detail.copy", { label })}
                disabled={!navigator.clipboard} onClick={() => {
                  void navigator.clipboard.writeText(value).then(() => toast.success(text("detail.copied")),
                    () => toast.error(text("detail.notAvailable", { label })))
                }}><Copy size={14} />{text("detail.copyShort")}</Button>}
            </div>
          })}</div>
          <div className="inline"><h3>{text("detail.payload")}</h3><small>{text("detail.payloadLines", { count: payload.split("\n").length })}</small></div>
          <pre dir="ltr">{payload}</pre>
          <Button variant="outline" onClick={onClose}>{text("detail.close")}</Button>
        </div>
      }}
    </Read>
  </>
}

export function AuditDetailSheetBody({ auditId, onClose }: { auditId: string | null, onClose: () => void }) {
  return <>{auditId && <Detail id={auditId} onClose={onClose} />}</>
}

export function AuditDetailSheet({ auditId, onClose }: AuditDetailSheetProps) {
  return <Sheet open={!!auditId} onOpenChange={open => { if (!open) onClose() }}>
    <SheetContent side="end">
      <AuditDetailSheetBody auditId={auditId || null} onClose={onClose} />
    </SheetContent>
  </Sheet>
}
