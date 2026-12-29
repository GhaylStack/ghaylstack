import {useTranslation} from "react-i18next";
import {Activity,RefreshCw} from "lucide-react";
import {Link} from "react-router-dom";
import {auditPredicate,listAudits} from "@/api/audits";
import {useAccess} from "@/auth/use-auth";
import {useSse} from "@/sse/sse-context";
import {useData} from "@/hooks/data";
import {formatDateTimeMono} from "@/lib/list-helpers";
import {EntityPageHeader} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Empty,Panel,Result} from "@/components/shared";
export function ActivityPage(){
  const {t} = useTranslation("activity");
  const can = useAccess();
  const history = can("AuditTrails.View");
  const {events,status,eventCount} = useSse();
  const recent = useData(["audits","activity"],signal=>listAudits({pageNumber:1,pageSize:25,excludeEventType:"Activity"},signal),history);
  const connected = status==="connected";
  return <>
    <EntityPageHeader icon={Activity} title={t("title")} description={t(history ? "descriptionWithHistory":"descriptionLiveOnly")}/>
    <Panel title={t("live.title")} body={t("live.caption")} action={<span className={"status-pill "+status}>
      <i className="dot"/>{t("status."+(connected?"streaming":status==="error"?"offline":status))}</span>}>
      {events.length ? <div aria-label={t("ariaLabel")} role="log" aria-live="polite">
        {events.map((event,index)=><details key={event.id+":"+event.receivedAt+":"+index}>
          <summary><strong>{event.type}</strong>{" · "}<bdi>{formatDateTimeMono(new Date(event.receivedAt).toISOString())}</bdi></summary>
          <pre>{typeof event.data==="string"?event.data:JSON.stringify(event.data,null,2)}</pre></details>)}
        <small>{t("shown",{count:eventCount})}</small></div> :
        <Empty title={t(connected ? "empty.listeningTitle":"empty.noEventsTitle")} body={t(connected ? "empty.listeningBody":"empty.offlineBody")}/>}
    </Panel>
    {history ? <Panel title={t("history.title")} body={t("history.caption",{size:25})}
      action={<div className="actions"><Link to="/system/audits">{t("history.auditTrail")}</Link>
        <Button variant="outline" aria-label={t("history.refreshAria")} disabled={recent.isFetching} onClick={()=>void recent.refetch()}>
          <RefreshCw/>{t("history.refresh")}</Button></div>}>
      <Result query={recent}>{data=>data.items.length ? data.items.map(row=><div key={row.id} className="apart">
        <strong>{auditPredicate(row)}</strong><span>{row.userName}</span><small><bdi>{formatDateTimeMono(row.occurredAtUtc)}</bdi></small>
      </div>) : <Empty title={t("history.emptyTitle")} body={t("history.emptyBody")}/>}</Result>
    </Panel> : <Panel title={t("liveOnly.title")}><p>{t("liveOnly.body")}</p></Panel>}
  </>;
}
