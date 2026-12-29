import { useState } from "react"
import { ClipboardList, RefreshCw } from "lucide-react"
import { AUDIT_EVENT_TYPES, AUDIT_SEVERITIES, getAuditSummary, listAudits,
  type AuditEventType, type AuditSeverity, type ListAuditsParams } from "@/api/audits"
import { useGrants } from "@/auth/use-auth"
import { Grid, Pager, Read } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { Entry } from "@/components/controls"
import { EntityPageHeader, FilterBar, Stat, StatStrip } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { Select } from "@/components/ui/select"
import { SectionRule } from "@/components/section-rule"
import { useRead } from "@/hooks/operations"
import { formatDateTime, formatNumber } from "@/lib/format"
import { useOperatorTerms } from "@/lib/operator-terms"
import { AuditingPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"
import { AuditDetailSheet } from "./detail"

function utc(value?: string) {
  return value && Number.isFinite(Date.parse(value + "Z")) ? new Date(value + "Z").toISOString() : undefined
}

export function AuditsListPage() {
  const text = useLabels("audits")
  const common = useLabels()
  const term = useOperatorTerms()
  const can = useGrants()
  const crossTenant = can(AuditingPermissions.AuditTrails.ViewCrossTenant)
  const [filter, setFilter] = useState<ListAuditsParams>({})
  const [open, inspect] = useState<string>()
  const [pageNumber, move] = useState(1)
  const summaryFilter = { fromUtc: utc(filter.fromUtc), toUtc: utc(filter.toUtc), tenantId: crossTenant ? filter.tenantId?.trim() : undefined }
  const filters = { ...filter, ...summaryFilter, pageNumber }
  const result = useRead("audits", filters, () => listAudits(filters))
  const summary = useRead("audit-summary", summaryFilter, () => getAuditSummary(summaryFilter))
  const count = Object.values(filter).filter(Boolean).length
  function change(next: ListAuditsParams) { move(1); setFilter({ ...filter, ...next }) }
  function clear() { move(1); setFilter({}) }
  return <>
    <EntityPageHeader icon={ClipboardList} title={text("list.title")} description={text("list.description")} total={result.data?.totalCount} unit="event">
      <Button variant="outline" disabled={result.isFetching || summary.isFetching}
        onClick={() => { void result.refetch(); void summary.refetch() }}><RefreshCw size={15} />{text("list.refresh")}</Button>
    </EntityPageHeader>
    <Read query={summary} failure={text("list.loadError")}>
      {row => <StatStrip>
        <Stat label={text("list.stat.total")} value={formatNumber(Object.values(row.eventsByType).reduce((sum, value) => sum + value, 0))}
          hint={text("list.stat.totalHint")} />
        <Stat label={text("list.stat.security")} value={formatNumber(row.eventsByType.Security ?? 0)} hint={text("list.stat.securityHint")} />
        <Stat label={text("list.stat.exceptions")} value={formatNumber(row.eventsByType.Exception ?? 0)} hint={text("list.stat.exceptionsHint")} />
        <Stat label={text("list.stat.errors")} value={formatNumber((row.eventsBySeverity.Error ?? 0) + (row.eventsBySeverity.Critical ?? 0))}
          hint={text("list.stat.errorsHint")} tone="danger" />
      </StatStrip>}
    </Read>
    <SectionRule crumbs={[{ label: "// " + common("filterBar.filters") }]} />
    <FilterBar>
      <input type="search" value={filter.search || ""} aria-label={text("list.searchAria")} placeholder={text("list.searchPlaceholder")}
        onChange={e => change({ search: e.target.value })} />
      <Select<AuditEventType> value={filter.eventType || ""} placeholder={text("list.allEventTypes")}
        onChange={value => change({ eventType: value || undefined })}
        options={AUDIT_EVENT_TYPES.map(value => ({ value, label: term(value) }))} />
      <Select<AuditSeverity> value={filter.severity || ""} placeholder={text("list.allSeverities")}
        onChange={value => change({ severity: value || undefined })}
        options={AUDIT_SEVERITIES.map(value => ({ value, label: term(value) }))} />
      <input aria-label={text("list.correlationAria")} placeholder={text("list.correlationPlaceholder")}
        value={filter.correlationId || ""} onChange={e => change({ correlationId: e.target.value })} />
      {crossTenant && <input aria-label={text("list.tenantAria")} placeholder={text("list.tenantPlaceholder")}
        value={filter.tenantId || ""} onChange={e => change({ tenantId: e.target.value })} />}
      {!!count && <Button variant="outline" onClick={clear}>{text("list.clearAll", { count })}</Button>}
    </FilterBar>
    <details>
      <summary>{text("detail.context")}</summary>
      <FilterBar>
        <Entry type="datetime-local" label={term("from")} value={filter.fromUtc || ""} onChange={e => change({ fromUtc: e.target.value })} />
        <Entry type="datetime-local" label={term("to")} value={filter.toUtc || ""} onChange={e => change({ toUtc: e.target.value })} />
        <Entry label={text("detail.tile.user")} value={filter.userId || ""} onChange={e => change({ userId: e.target.value })} />
        <Entry label={text("detail.tile.source")} value={filter.source || ""} onChange={e => change({ source: e.target.value })} />
        <Entry label={text("detail.field.traceId")} value={filter.traceId || ""} onChange={e => change({ traceId: e.target.value })} />
      </FilterBar>
    </details>
    <Read query={result} loading={text("list.loading")} failure={text("list.loadError")}>
      {page => <>
        <Grid items={page.items} keyOf={row => row.id} title={text("list.title")}
          columns={[term("event"), term("severity"), text("detail.tile.occurredAt"), text("detail.tile.user"),
            text("detail.tile.tenant"), text("detail.tile.source"), text("detail.field.correlationId")]}
          empty={<EmptyState title={text("list.empty.title")} description={text(count ? "list.empty.withFilters" : "list.empty.noData")}
            action={!!count && <Button variant="outline" onClick={clear}>{text("list.empty.clearFilters")}</Button>} />}
          render={row => [
            term(row.eventType),
            <Badge variant={["Critical", "Error"].includes(row.severity) ? "danger" : row.severity === "Warning" ? "warning" : "muted"}>
              {term(row.severity)}
            </Badge>, formatDateTime(row.occurredAtUtc), row.userName || row.userId, row.tenantId,
            <Button variant="link" onClick={() => inspect(row.id)}><bdi>{row.source || term("open")}</bdi></Button>,
            <code dir="ltr">{row.correlationId ? text("row.corr", { id: row.correlationId }) : "—"}</code>,
          ]} />
        <Pager result={page} move={move} noun={text("list.noun")} />
      </>}
    </Read>
    <AuditDetailSheet auditId={open} onClose={() => inspect(undefined)} />
  </>
}
