import { Activity, RefreshCw } from "lucide-react"
import { getLiveness, getReadiness, type HealthResult } from "@/api/health"
import { EntityPageHeader, Stat, StatStrip } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { useRead } from "@/hooks/operations"
import { useLabels } from "@/lib/text"

const seconds = 30
function Indicator({ status }: { status?: string }) {
  const text = useLabels("health")
  const key = ["Healthy", "Degraded", "Unhealthy"].includes(status ?? "") ? status!.toLowerCase() : "unknown"
  return <Badge variant={key === "healthy" ? "success" : key === "degraded" ? "warning" : key === "unhealthy" ? "danger" : "muted"}>
    {text("status." + key)}
  </Badge>
}

function Probe({ label, data, error }: { label: string, data?: HealthResult, error: Error | null }) {
  const text = useLabels("health")
  return <section className="card stack">
    <header><h2 className="inline">{text("probe." + label + ".title")}
      <Indicator status={error ? "Unhealthy" : data?.status} /></h2><p>{text("probe." + label + ".description")}</p></header>
    {error ? <p role="alert">{text("error." + label)} {error.message}</p> :
      !data ? <p role="status">{text("probing")}</p> : data.results.length === 0 ?
        <div><h3>{text("noChecks")}</h3><p>{text("noChecksDetail", { status: data.status })}</p></div> :
        data.results.map(check => <div className="row" key={check.name}>
          <div className="grow">
            <h3 className="inline"><bdi>{check.name}</bdi><Indicator status={check.status} /></h3>
            {check.description && <p>{check.description}</p>}
            {check.details && <pre dir="ltr">{JSON.stringify(check.details, null, 2)}</pre>}
          </div>
          <code>{text("durationMs", { ms: check.durationMs })}</code>
        </div>)}
  </section>
}

export function HealthPage() {
  const text = useLabels("health")
  const options = { refetchInterval: seconds * 1000, retry: false }
  const live = useRead("health", "live", getLiveness, options)
  const ready = useRead("health", "ready", getReadiness, options)
  const checks = ready.data?.results ?? []
  const count = (status: string) => checks.filter(entry => entry.status === status).length
  const degraded = count("Degraded")
  const failing = count("Unhealthy")
  return <>
    <EntityPageHeader icon={Activity} title={text("title")}
      description={text("description", { seconds, live: "/health/live", ready: "/health/ready" })}>
      <Button variant="outline" disabled={live.isFetching || ready.isFetching}
        onClick={() => { void live.refetch(); void ready.refetch() }}><RefreshCw size={16} />{text("refresh")}</Button>
    </EntityPageHeader>
    <StatStrip>
      <Stat label={text("stat.liveness")} value={<Indicator status={live.error ? "Unhealthy" : live.data?.status} />} hint={text("stat.livenessHint")} />
      <Stat label={text("stat.readiness")} value={<Indicator status={ready.error ? "Unhealthy" : ready.data?.status} />} hint={text("stat.readinessHint")} />
      <Stat label={text("stat.checksHealthy")} value={count("Healthy")} hint={text("stat.checksHealthyHint", { total: checks.length })} />
      <Stat label={text("stat.checksFailing")} value={degraded + failing}
        hint={text(degraded ? "stat.checksFailingHintDegraded" : "stat.checksFailingHint", { degraded, failing })} />
    </StatStrip>
    <Probe label="liveness" data={live.data} error={live.error} />
    <Probe label="readiness" data={ready.data} error={ready.error} />
  </>
}
