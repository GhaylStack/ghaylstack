import {useState} from "react";
import {useTranslation} from "react-i18next";
import {Activity,RefreshCw} from "lucide-react";
import {getReadiness,type HealthSnapshot} from "@/api/health";
import {useData} from "@/hooks/data";
import {formatDateTimeMono,formatNumber} from "@/lib/list-helpers";
import {Button} from "@/components/ui/button";
import {EntityPageHeader,EntityDetailStat} from "@/components/list";
import {Empty,Panel,Result} from "@/components/shared";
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
          {data.results.length ? data.results.map(row=><details key={row.name}>
            <summary><strong>{row.name}</strong>{" · "}{t("status."+row.status)}{" · "}<bdi>{ms(row.durationMs)}</bdi></summary>
            <p>{row.description || t("noDescription")}</p>
            {row.details ? <pre>{JSON.stringify(row.details,null,2)}</pre>:<small>{t("noDetails")}</small>}
          </details>) : <Empty title={t("empty.title")}/>}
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
