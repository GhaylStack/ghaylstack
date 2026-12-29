import {useState,useId} from "react";
import {useTranslation} from "react-i18next";
import {Activity,RefreshCw} from "lucide-react";
import {getReadiness,type HealthEntry,type HealthSnapshot} from "@/api/health";
import {useData} from "@/hooks/data";
import {formatDateTimeMono,formatNumber} from "@/lib/list-helpers";
import {Button} from "@/components/ui/button";
import {EntityPageHeader,EntityDetailStat} from "@/components/list";
import {Empty,Panel,Result} from "@/components/shared";
function Dependency({row}:{row:HealthEntry}) {
  const {t} = useTranslation("health");
  const [expanded,setExpanded] = useState(false);
  const description = useId();
  const duration = formatNumber(row.durationMs)+" ms";
  return <article className="stack">
    <h3><button type="button" className="record apart" aria-expanded={expanded} aria-controls={description}
      onClick={()=>setExpanded(!expanded)}>
      <bdi>{row.name}</bdi>
      <span className="badge">{t("status."+row.status)}</span>
      <bdi>{duration}</bdi>
    </button></h3>
    <div id={description} hidden={!expanded}>
      <p>{row.description || t("noDescription")}</p>
      <div className="apart"><strong>{t("latencyBudget")}</strong><bdi>{t("latencyBudgetValue",{value:duration})}</bdi></div>
      <meter min={0} max={500} high={333} optimum={0} value={Math.max(0,Math.min(500,row.durationMs))}
        aria-label={t("latencyBudget")} aria-valuetext={duration}/>
      <p>{t("latencyBudgetHint")}</p>
      {row.details && Object.keys(row.details).length ?
        <dl className="facts">{Object.entries(row.details).map(([key,value])=>
          <div className="fact" key={key}><dt><bdi>{key}</bdi></dt>
            <dd>{typeof value==="string" ? <bdi>{value}</bdi> : <pre>{JSON.stringify(value,null,2)}</pre>}</dd></div>)}</dl>
        : <small>{t("noDetails")}</small>}
    </div>
  </article>;
}

export function HealthPage(){
  const {t} = useTranslation("health");
  const [live,setLive] = useState(true);
  const [history,setHistory] = useState<HealthSnapshot[]>([]);
  const probe = useData(["health","page"],async signal=>{
    const result = await getReadiness(signal);
    if(!signal.aborted) setHistory(old=>[result,...old].slice(0,20));
    return result;
  },true,live ? 30000:undefined,0);
  const ms = (value:number)=>formatNumber(value)+" ms";
  return <>
    <EntityPageHeader title={t("title")} icon={Activity} description={t("eyebrow")}>
      <Button variant="outline" onClick={()=>setLive(!live)} title={t(live ? "pauseTitle":"resumeTitle")}>
        {t(live ? "live":"paused")} {live && t("pollIntervalValue",{seconds:30})}</Button>
      <Button disabled={probe.isFetching} onClick={()=>void probe.refetch()}><RefreshCw/>{t("refresh")}</Button>
    </EntityPageHeader>
    <Result query={probe}>{data=>{
      const slow = [...data.results].sort((a,b)=>b.durationMs-a.durationMs)[0];
      return <>
        <section className={"notice "+(data.status==="Healthy" ? "success":data.status==="Degraded" ? "warning":"error")}>
          <div><h2>{t("hero."+data.status+".headline")}</h2><p>{t("hero."+data.status+".subline")}</p></div>
          <bdi className="push">{t("http",{code:data.httpStatus})}</bdi>
        </section>
        <div className="metrics">
          <EntityDetailStat label={t("vital.checks")} value={data.results.length}/>
          <EntityDetailStat label={t("vital.roundTrip")} value={ms(data.roundTripMs)}/>
          <EntityDetailStat label={t("vital.slowest")} value={slow ? slow.name+" · "+ms(slow.durationMs):"—"}/>
          <EntityDetailStat label={t("vital.lastPoll")} value={<bdi>{formatDateTimeMono(data.fetchedAt)}</bdi>}/>
        </div>
        <Panel title={t("dependencies")}>
          {data.results.length ? data.results.map(row=><Dependency key={row.name} row={row}/>) :
            <Empty title={t("empty.title")} body={<>{t("empty.bodyPre")}<code>AddHealthChecks()</code>{t("empty.bodyPost")}</>}/>}

        </Panel>
        <Panel title={t("recentPolls")}>
          <div className="actions" role="group" aria-label={t("historyAria")}>{history.map(row=>
            <span className="badge" key={row.fetchedAt} title={t("historyTick",{status:t("status."+row.status),time:formatDateTimeMono(row.fetchedAt)})}>
              {ms(row.roundTripMs)}</span>)}</div>
        </Panel>
      </>;
    }}</Result>
  </>;
}
