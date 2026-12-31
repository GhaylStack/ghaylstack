import { useState } from "react"
import type { ParseKeys } from "i18next"
import { Copy, RefreshCw, ScrollText } from "lucide-react"
import { useTranslation } from "react-i18next"
import { toast } from "sonner"
import {
  AUDIT_TAG_LABELS,
  AuditEventType,
  AuditSeverity,
  auditPredicate,
  decodeTags,
  getAuditById,
  getAuditsByCorrelation,
  getAuditSummary,
  listAudits,
  severityRank,
  type AuditDetailDto,
  type AuditSummaryAggregateDto,
  type AuditSummaryDto,
  type ListAuditsQuery,
} from "@/api/audits"
import { EntityPageHeader, EntitySearch } from "@/components/list"
import { Empty, Modal, Pager, Panel, Result, Select, Table } from "@/components/shared"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { useData, useDebounced, useFilters } from "@/hooks/data"
import { formatDateTimeMono, formatNumber } from "@/lib/list-helpers"
import { statusKey } from "@/lib/status-keys"

const PAGE_SIZE = 25
const initialFilters: ListAuditsQuery = {}
const eventTypes = Object.values(AuditEventType)
const severities = Object.values(AuditSeverity)

const eventKeys = {
  None: "eventType.none",
  EntityChange: "eventType.entity",
  Security: "eventType.security",
  Activity: "eventType.activity",
  Exception: "eventType.exception",
} as const

const severityKeys = {
  None: "severity.none",
  Trace: "severity.trace",
  Debug: "severity.debug",
  Information: "severity.info",
  Warning: "severity.warn",
  Error: "severity.error",
  Critical: "severity.critical",
} as const

const tagKeys = {
  PiiMasked: "tag.piiMasked",
  OutOfQuota: "tag.quotaExceeded",
  Sampled: "tag.sampled",
  RetainedLong: "tag.retained",
  HealthCheck: "tag.healthCheck",
  Authentication: "tag.auth",
  Authorization: "tag.authz",
} as const

function useAuditText() {
  const { t } = useTranslation("audits")

  function label(keys: Readonly<Record<string, ParseKeys<"audits">>>, value: string) {
    const key = statusKey(keys, value)
    return key ? t(key) : value
  }

  return {
    t,
    eventLabel: (value: AuditEventType) => label(eventKeys, value),
    severityLabel: (value: AuditSeverity) => label(severityKeys, value),
    tagLabel: (value: string) => label(tagKeys, value),
  }
}

function Summary({ data, total }: { data: AuditSummaryAggregateDto; total: number }) {
  const { t } = useTranslation("audits")
  const counts = data.eventsBySeverity
  const severe = (counts[AuditSeverity.Error] ?? 0) + (counts[AuditSeverity.Critical] ?? 0)
  const sources = Object.entries(data.eventsBySource)
    .sort(([, a], [, b]) => b - a)
    .slice(0, 3)

  return (
    <dl className="metrics">
      <div className="metric">
        <dt>{t("summary.events")}</dt>
        <dd><strong>{formatNumber(total)}</strong></dd>
      </div>
      <div className="metric">
        <dt>{t("summary.severity.warn")}</dt>
        <dd><strong>{formatNumber(counts[AuditSeverity.Warning] ?? 0)}</strong></dd>
      </div>
      <div className="metric">
        <dt>{t("summary.severity.err")}</dt>
        <dd><strong>{formatNumber(severe)}</strong></dd>
      </div>
      <div className="metric">
        <dt>{t("summary.topSources")}</dt>
        <dd>
          {sources.map(([source, count]) => (
            <div className="apart" key={source}>
              <bdi>{source}</bdi>
              <bdi>{formatNumber(count)}</bdi>
            </div>
          ))}
        </dd>
      </div>
    </dl>
  )
}

const identityFilters = [
  ["correlationId", "filter.field.correlation"],
  ["traceId", "filter.field.trace"],
  ["userId", "filter.field.user"],
] as const

function dateBound(value: string, edge: "start" | "end"): string | undefined {
  if (!value) return undefined
  return value + (edge === "start" ? "T00:00:00.000Z" : "T23:59:59.999Z")
}

interface FilterProps {
  filters: ListAuditsQuery
  change: (patch: ListAuditsQuery) => void
}

function Filters({ filters, change }: FilterProps) {
  const { t, eventLabel, severityLabel, tagLabel } = useAuditText()
  const { t: common } = useTranslation("common")
  const { t: reports } = useTranslation("reports")
  const bits = filters.tags ?? 0

  return (
    <div className="stack">
      <div className="tabs" role="group" aria-label={t("filter.type")}>
        <button
          type="button"
          aria-pressed={filters.eventType === undefined}
          onClick={() => change({ eventType: undefined })}
        >
          {common("list.all")}
        </button>
        {eventTypes.map((eventType) => (
          <button
            type="button"
            key={eventType}
            aria-pressed={filters.eventType === eventType}
            onClick={() => change({ eventType, excludeEventType: undefined })}
          >
            {eventLabel(eventType)}
          </button>
        ))}
      </div>

      <div className="filters">
        <EntitySearch
          value={filters.search ?? ""}
          placeholder={t("page.searchPlaceholder")}
          onChange={(search) => change({ search })}
        />
        <Select
          label={t("filter.severity")}
          all={common("list.all")}
          options={severities.map((level) => [level, severityLabel(level)] as const)}
          value={filters.severity}
          onChange={(value) => change({ severity: severities.find((level) => level === value) })}
        />
        <label className="field">
          {t("filter.field.source")}
          <input
            dir="auto"
            value={filters.source ?? ""}
            placeholder={t("filter.field.sourcePlaceholder")}
            onChange={(event) => change({ source: event.currentTarget.value || undefined })}
          />
        </label>
      </div>

      <details>
        <summary>{t("filter.advanced")}</summary>
        <div className="filters">
          <label className="field">
            {reports("from")}
            <input
              type="date"
              value={filters.fromUtc?.slice(0, 10) ?? ""}
              onChange={(event) => change({ fromUtc: dateBound(event.currentTarget.value, "start") })}
            />
          </label>
          <label className="field">
            {reports("to")}
            <input
              type="date"
              value={filters.toUtc?.slice(0, 10) ?? ""}
              onChange={(event) => change({ toUtc: dateBound(event.currentTarget.value, "end") })}
            />
          </label>
          {identityFilters.map(([field, key]) => (
            <label className="field" key={field}>
              {t(key)}
              <input
                dir="auto"
                value={filters[field] ?? ""}
                onChange={(event) => change({ [field]: event.currentTarget.value || undefined })}
              />
            </label>
          ))}
        </div>
        <div className="actions">
          <label className="row">
            <input
              type="checkbox"
              checked={filters.excludeEventType === AuditEventType.Activity}
              onChange={(event) => change({
                eventType: undefined,
                excludeEventType: event.currentTarget.checked ? AuditEventType.Activity : undefined,
              })}
            />
            {t("filter.hideSystem")}
          </label>
          {AUDIT_TAG_LABELS.map(({ name, flag }) => (
            <label key={flag} className="row">
              <input
                type="checkbox"
                checked={(bits & flag) !== 0}
                onChange={(event) => {
                  const tags = event.currentTarget.checked ? bits | flag : bits & ~flag
                  change({ tags: tags || undefined })
                }}
              />
              {tagLabel(name)}
            </label>
          ))}
        </div>
      </details>
    </div>
  )
}

function severityTone(severity: AuditSeverity): "danger" | "warning" | "info" {
  if (severityRank(severity) > 4) return "danger"
  return severity === AuditSeverity.Warning ? "warning" : "info"
}

function Occurred({ value }: { value: string }) {
  return <time dateTime={value}><bdi>{formatDateTimeMono(value)}</bdi></time>
}

interface AuditRowsProps {
  rows: AuditSummaryDto[]
  select: (id: string) => void
}

function AuditRows({ rows, select }: AuditRowsProps) {
  const { t, eventLabel, severityLabel } = useAuditText()

  if (!rows.length) return <Empty title={t("empty.title")} body={t("empty.body")} />

  return (
    <Table headers={[t("col.event"), t("col.actor"), t("col.severity"), t("col.timestamp")]}>
      {rows.map((row) => (
        <tr key={row.id}>
          <td>
            <Button type="button" variant="link" onClick={() => select(row.id)}>
              <bdi>{row.source || auditPredicate(row)}</bdi>
            </Button>
            <div><bdi>{eventLabel(row.eventType)}</bdi></div>
          </td>
          <td><bdi>{row.userName || row.userId || t("actor.system")}</bdi></td>
          <td>
            <Badge variant={severityTone(row.severity)}>
              <bdi>{severityLabel(row.severity)}</bdi>
            </Badge>
          </td>
          <td><Occurred value={row.occurredAtUtc} /></td>
        </tr>
      ))}
    </Table>
  )
}

function Identity({ detail }: { detail: AuditDetailDto }) {
  const { t, tagLabel } = useAuditText()
  const fields = [
    ["drawer.field.auditId", detail.id],
    ["drawer.field.occurred", formatDateTimeMono(detail.occurredAtUtc)],
    ["drawer.field.received", formatDateTimeMono(detail.receivedAtUtc)],
    ["drawer.field.source", detail.source],
    ["drawer.field.user", detail.userName],
    ["drawer.field.userId", detail.userId],
    ["drawer.field.traceId", detail.traceId],
    ["drawer.field.spanId", detail.spanId],
    ["drawer.field.requestId", detail.requestId],
    ["drawer.field.correlationId", detail.correlationId],
  ] as const
  const tags = decodeTags(detail.tags)

  async function copy(value: string) {
    try {
      await navigator.clipboard.writeText(value)
      toast.success(t("drawer.copied"))
    } catch {
      toast.error(t("drawer.error.title"))
    }
  }

  return (
    <section className="stack">
      <h4>{t("drawer.section.identity")}</h4>
      <dl className="facts">
        {fields.map(([key, value]) => value ? (
          <div className="fact" key={key}>
            <dt>{t(key)}</dt>
            <dd className="apart">
              <bdi style={{ overflowWrap: "anywhere" }}>{value}</bdi>
              <Button
                type="button"
                variant="ghost"
                aria-label={`${t("drawer.copy")} ${t(key)}`}
                onClick={() => void copy(value)}
              >
                <Copy className="icon" aria-hidden="true" />
              </Button>
            </dd>
          </div>
        ) : null)}
      </dl>
      {tags.length > 0 && (
        <div className="actions">
          {tags.map((name) => (
            <Badge key={name} variant="outline"><bdi>{tagLabel(name)}</bdi></Badge>
          ))}
        </div>
      )}
    </section>
  )
}

interface DrawerProps {
  selected: string
  close: () => void
  select: (id: string) => void
  filter: (patch: ListAuditsQuery) => void
}

interface RelatedProps {
  correlationId: string
  selected: string
  select: (id: string) => void
}

function RelatedEvents({ correlationId, selected, select }: RelatedProps) {
  const { t } = useTranslation("audits")
  const related = useData(["audits", "related", correlationId], (signal) =>
    getAuditsByCorrelation(correlationId, undefined, signal),
  )

  return (
    <section className="stack">
      <h4>{t("drawer.section.related")}</h4>
      <Result query={related}>
        {(rows) => rows.length ? rows.map((row) => (
          <Button
            key={row.id}
            type="button"
            variant="ghost"
            className="apart"
            disabled={row.id === selected}
            onClick={() => select(row.id)}
          >
            <bdi>{auditPredicate(row)}</bdi>
            <Occurred value={row.occurredAtUtc} />
          </Button>
        )) : <p>{t("drawer.related.empty")}</p>}
      </Result>
    </section>
  )
}

function AuditDrawer({ selected, close, select, filter }: DrawerProps) {
  const { t } = useTranslation("audits")
  const detail = useData(["audits", "detail", selected], (signal) =>
    getAuditById(selected, signal),
  )

  function apply(patch: ListAuditsQuery) {
    filter(patch)
    close()
  }

  return (
    <Modal
      open
      sheet
      close={close}
      title={t("drawer.srTitle")}
      description={t("drawer.srDescription")}
    >
      <Result query={detail}>
        {(event) => {
          const { traceId, correlationId, payload } = event
          return (
            <div className="stack">
              <h3><bdi>{auditPredicate(event)}</bdi></h3>
              {(traceId || correlationId) && (
                <div className="actions">
                  {traceId && (
                    <Button type="button" variant="outline" onClick={() => apply({ traceId })}>
                      {t("drawer.allByTrace")}
                    </Button>
                  )}
                  {correlationId && (
                    <Button type="button" variant="outline" onClick={() => apply({ correlationId })}>
                      {t("drawer.allByCorrelation")}
                    </Button>
                  )}
                </div>
              )}
              <Identity detail={event} />
              <section>
                <h4>{t("drawer.section.payload")}</h4>
                <pre dir="auto" style={{ whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>
                  {typeof payload === "string" ? payload : JSON.stringify(payload, null, 2)}
                </pre>
              </section>
              {correlationId && (
                <RelatedEvents correlationId={correlationId} selected={selected} select={select} />
              )}
            </div>
          )
        }}
      </Result>
    </Modal>
  )
}

export function AuditsPage() {
  const { t } = useTranslation("audits")
  const { filters, page, setPage, change, reset } = useFilters(initialFilters)
  const [selected, setSelected] = useState("")
  const search = useDebounced(filters.search, 300)
  const query: ListAuditsQuery = {
    ...filters,
    // Reset clears the search immediately, including any pending keystrokes.
    search: filters.search === undefined ? undefined : search,
    pageNumber: page,
    pageSize: PAGE_SIZE,
  }
  const dateRange = { fromUtc: filters.fromUtc, toUtc: filters.toUtc }
  const list = useData(["audits", "list", query], (signal) => listAudits(query, signal))
  const summary = useData(["audits", "summary", dateRange], (signal) =>
    getAuditSummary(dateRange, signal),
  )
  const total = list.data?.totalCount ?? 0

  function refresh() {
    void list.refetch()
    void summary.refetch()
  }

  return (
    <div className="stack">
      <EntityPageHeader
        icon={ScrollText}
        title={t("page.title")}
        description={t("page.description")}
      >
        <Button type="button" variant="outline" onClick={refresh}>
          <RefreshCw className="icon" aria-hidden="true" />
          {t("page.refresh")}
        </Button>
      </EntityPageHeader>

      {summary.data && <Summary data={summary.data} total={total} />}

      <Panel
        title={t("page.count", { count: total })}
        action={
          <Button type="button" variant="ghost" onClick={reset}>
            {t("filter.reset")}
          </Button>
        }
      >
        <Filters filters={filters} change={change} />
        <Result query={list}>
          {(data) => (
            <>
              <AuditRows rows={data.items} select={setSelected} />
              <Pager page={page} total={data.totalCount} size={PAGE_SIZE} change={setPage} />
            </>
          )}
        </Result>
      </Panel>

      {selected && (
        <AuditDrawer
          selected={selected}
          close={() => setSelected("")}
          select={setSelected}
          filter={change}
        />
      )}
    </div>
  )
}
