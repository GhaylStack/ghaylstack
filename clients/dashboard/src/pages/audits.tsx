import {useState} from "react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {ScrollText,RefreshCw,Copy} from "lucide-react";
import {
  AuditSeverity,AuditEventType,AUDIT_TAG_LABELS,listAudits,getAuditById,getAuditSummary,getAuditsByCorrelation,
  auditPredicate,decodeTags,severityRank,type ListAuditsQuery,
} from "@/api/audits";
import {useData,useDebounced,useFilters} from "@/hooks/data";
import {formatDateTimeMono,formatNumber} from "@/lib/list-helpers";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
import {Modal,Pager,Panel,Result,Select,Table,Empty} from "@/components/shared";

const typeKeys = {EntityChange:"entity",Security:"security",Activity:"activity",Exception:"exception",None:"none"};
const severityKeys = {Trace:"trace",Debug:"debug",Information:"info",Warning:"warn",Error:"error",Critical:"critical",None:"none"};
const tags:Record<string,string> = {PiiMasked:"piiMasked",OutOfQuota:"quotaExceeded",Sampled:"sampled",RetainedLong:"retained",
  HealthCheck:"healthCheck",Authentication:"auth",Authorization:"authz"};
function Drawer({selected,close,select,filter}:{selected:string;close:()=>void;select:(id:string)=>void;filter:(q:ListAuditsQuery)=>void}) {
  const {t} = useTranslation("audits");
  const detail = useData(["audits","detail",selected],signal=>getAuditById(selected,signal));
  const correlation = detail.data?.correlationId;
  const related = useData(["audits","related",correlation],signal=>getAuditsByCorrelation(correlation!,{},signal),!!correlation);
  return <Modal sheet open close={close} title={t("drawer.srTitle")} description={t("drawer.srDescription")}>
    <Result query={detail}>{row=><>
      <h2>{auditPredicate(row)}</h2>
      <h3>{t("drawer.section.identity")}</h3>
      <dl className="facts">
        {Object.entries({auditId:row.id,occurred:formatDateTimeMono(row.occurredAtUtc),received:formatDateTimeMono(row.receivedAtUtc),
          source:row.source,user:row.userName,userId:row.userId,traceId:row.traceId,spanId:row.spanId,
          requestId:row.requestId,correlationId:row.correlationId}).map(([key,value])=>value &&
          <div className="fact" key={key}><dt>{t("drawer.field."+key)}</dt>
            <dd><bdi>{value}</bdi><button className="icon" type="button" aria-label={t("drawer.copy")+" "+t("drawer.field."+key)}
              onClick={()=>void navigator.clipboard.writeText(value).then(()=>toast.success(t("drawer.copied"))).catch(()=>toast.error(t("drawer.error.title")))}><Copy/></button></dd>
          </div>)}
      </dl>
      <div className="actions">{decodeTags(row.tags).map(tag=><Badge key={tag}>{t("tag."+tags[tag])}</Badge>)}</div>
      <h3>{t("drawer.section.payload")}</h3>
      <pre>{typeof row.payload==="string" ? row.payload:JSON.stringify(row.payload,null,2)}</pre>
      {row.traceId && <Button variant="outline" onClick={()=>filter({traceId:row.traceId!})}>{t("drawer.allByTrace")}</Button>}
      {correlation && <>
        <Button variant="outline" onClick={()=>filter({correlationId:correlation})}>{t("drawer.allByCorrelation")}</Button>
        <h3>{t("drawer.section.related")}</h3>
        <Result query={related}>{rows=>rows.length ? rows.map(item=>
          <button type="button" className="record" key={item.id} disabled={selected===item.id}
            onClick={()=>select(item.id)}>{auditPredicate(item)} <small>{formatDateTimeMono(item.occurredAtUtc)}</small></button>) :
          <Empty title={t("drawer.related.empty")}/>}</Result>
      </>}
    </>}</Result>
  </Modal>;
}
export function AuditsPage() {
  const {t} = useTranslation("audits");
  const [selected,select] = useState("");
  const {filters,change,page,setPage,reset} = useFilters<ListAuditsQuery>({});
  const search = useDebounced(filters.search);
  const query = {...filters,search,pageNumber:page,pageSize:25};
  const list = useData(["audits","list",query],signal=>listAudits(query,signal));
  const window = {fromUtc:filters.fromUtc,toUtc:filters.toUtc};
  const summary = useData(["audits","summary",window],signal=>getAuditSummary(window,signal));
  const count = list.data?.totalCount ?? 0;
  const stats = summary.data;
  return <>
    <EntityPageHeader icon={ScrollText} title={t("page.title")} description={t("page.description")}>
      <Button onClick={()=>{void list.refetch();void summary.refetch();}}><RefreshCw/>{t("page.refresh")}</Button>
    </EntityPageHeader>
    {stats && <div className="metrics">
      <div className="metric"><span>{t("summary.events")}</span><strong>{formatNumber(count)}</strong></div>
      <div className="metric"><span>{t("summary.severity.warn")}</span><strong>{formatNumber(stats.eventsBySeverity?.Warning ?? 0)}</strong></div>
      <div className="metric"><span>{t("summary.severity.err")}</span><strong>{formatNumber((stats.eventsBySeverity?.Error ?? 0)+(stats.eventsBySeverity?.Critical ?? 0))}</strong></div>
      <div className="metric"><span>{t("summary.topSources")}</span>{Object.entries(stats.eventsBySource ?? {}).sort((a,b)=>b[1]-a[1]).slice(0,3)
        .map(([source,n])=><small key={source}><bdi>{source}</bdi>{" · "}{formatNumber(n)}</small>)}</div>
    </div>}
    <Panel title={t("page.count",{count})} action={<Button variant="ghost" onClick={reset}>{t("filter.reset")}</Button>}>
      <div className="tabs" role="group" aria-label={t("filter.type")}>
        <button type="button" aria-pressed={!filters.eventType} onClick={()=>change({eventType:undefined})}>{t("common:list.all")}</button>
        {Object.values(AuditEventType).map(type=><button type="button" key={type} aria-pressed={filters.eventType===type}
          onClick={()=>change({eventType:type,excludeEventType:undefined})}>{t("eventType."+typeKeys[type])}</button>)}
      </div>
      <div className="filters">
        <EntitySearch placeholder={t("page.searchPlaceholder")} value={filters.search ?? ""} onChange={search=>change({search})}/>
        <Select label={t("filter.severity")} value={filters.severity} onChange={value=>change({severity:(value || undefined) as AuditSeverity|undefined})}
          options={Object.values(AuditSeverity).map(key=>[key,t("severity."+severityKeys[key])])}/>
        <label className="field">{t("filter.field.source")}<input value={filters.source ?? ""}
          placeholder={t("filter.field.sourcePlaceholder")} onChange={e=>change({source:e.target.value})}/></label>
      </div>
      <details><summary>{t("filter.advanced")}</summary>
        <div className="filters">
          {(["fromUtc","toUtc"] as const).map(key=><label className="field" key={key}>{t(key==="fromUtc" ? "reports:from":"reports:to")}
            <input type="date" value={filters[key]?.slice(0,10) ?? ""} onChange={e=>change({[key]:e.target.value ?
              e.target.value+(key==="fromUtc" ? "T00:00:00.000Z":"T23:59:59.999Z"):undefined})}/></label>)}
          {(["correlationId","traceId","userId"] as const).map(key=><label className="field" key={key}>{t("filter.field."+key.slice(0,-2))}
            <input value={filters[key] ?? ""} onChange={e=>change({[key]:e.target.value})}/></label>)}
          <label className="row"><input type="checkbox" checked={filters.excludeEventType==="Activity"}
            onChange={e=>change({eventType:undefined,excludeEventType:e.target.checked?"Activity":undefined})}/>{t("filter.hideSystem")}</label>
        </div>
        <div className="actions">{AUDIT_TAG_LABELS.map(tag=><label key={tag.name} className="row"><input type="checkbox"
          checked={Boolean((filters.tags ?? 0)&tag.flag)} onChange={()=>change({tags:((filters.tags ?? 0)^tag.flag) || undefined})}/>{t("tag."+tags[tag.name])}</label>)}</div>
      </details>
      <Result query={list}>{data=><>
        {data.items.length ? <Table headers={["event","actor","severity","timestamp"].map(v=>t("col."+v))}>
          {data.items.map(row=><tr key={row.id}><td>
            <Button variant="link" onClick={()=>select(row.id)}><bdi>{row.source || auditPredicate(row)}</bdi></Button>
            <small>{t("eventType."+typeKeys[row.eventType])}</small></td>
            <td><bdi>{row.userName || row.userId || t("actor.system")}</bdi></td>
            <td><Badge variant={severityRank(row.severity)>4?"danger":row.severity==="Warning"?"warning":"info"}>
              {severityKeys[row.severity] ? t("severity."+severityKeys[row.severity]):row.severity}</Badge></td>
            <td><bdi>{formatDateTimeMono(row.occurredAtUtc)}</bdi></td></tr>)}
        </Table>:<Empty title={t("empty.title")} body={t("empty.body")}/>}
        <Pager total={data.totalCount} page={page} size={25} change={setPage}/>
      </>}</Result>
    </Panel>
    {selected && <Drawer selected={selected} close={()=>select("")} select={select} filter={patch=>{change(patch);select("");}}/>}
  </>;
}
