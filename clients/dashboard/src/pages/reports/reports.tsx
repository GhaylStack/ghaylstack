import {useState} from "react";
import {useTranslation} from "react-i18next";
import {FileBarChart} from "lucide-react";
import {listReports,listUnits,preview,exportReport,type Definition,type ReportFormat,type Parameters} from "@/api/reports";
import {TICKET_PRIORITIES,TICKET_STATUSES} from "@/api/tickets";
import {useAccess} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {saveBlob} from "@/lib/download";
import {formatNumber,formatTimestamp,formatDate} from "@/lib/list-helpers";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Empty,Panel,Result,Table,Select,Pager} from "@/components/shared";

function Report({report}:{report:Definition}) {
  const {t,i18n} = useTranslation("reports");
  const can = useAccess();
  const [draft,setDraft] = useState<Parameters>({});
  const [applied,apply] = useState<Parameters>({});
  const [page,setPage] = useState(1);
  const [generation,request] = useState(0);
  const size = Math.min(25,report.maxPreviewSize || 25);
  const has = (name:string)=>report.filters.includes(name);
  const units = useData(["reports","units",report.id,i18n.language],()=>listUnits(report.id),has("unitId"));
  const query = useData(["reports","preview",report.id,applied,page,generation,i18n.language],
    signal=>preview(report.id,{...applied,page,pageSize:size},signal));
  const action = useAction();
  const dirty = Object.keys({...draft,...applied}).some(key=>draft[key as keyof Parameters]!==applied[key as keyof Parameters]);
  const exporting = !query.isSuccess || query.isFetching || dirty || action.pending;
  function change(key:keyof Parameters,value:string) {setDraft(previous=>({...previous,[key]:value || undefined}));}
  function exportAs(format:ReportFormat) {
    if(!can("Reporting.Export") || exporting || !report.formats.includes(format)) return;
    if(format==="print") { window.print();return; }
    void action.run(()=>exportReport({id:report.id,format,parameters:applied}),blob=>saveBlob(blob,report.id+"."+format));
  }
  function display(value:string|number|boolean|null,column?:Definition["columns"][number]) {
    if(value===null || value===undefined) return "—";
    if(typeof value==="boolean") return t(value?"yes":"no");
    if(typeof value==="number") return formatNumber(value);
    if(column && /date|utc|time/i.test(column.type)) return column.type.toLowerCase()==="date" ? formatDate(value):formatTimestamp(value);
    if(/^[A-Z][A-Za-z]+$/.test(value) && i18n.exists("reports:"+value)) return t(value);
    return value;
  }
  return <Panel title={report.name} body={report.description}>
    <form className="filters" onSubmit={event=>{event.preventDefault();apply({...draft});setPage(1);request(v=>v+1);}}>
      {(["from","to"] as const).map(key=>has(key) && <label className="field" key={key}>{t(key)}
        <input type="date" value={draft[key] ?? ""} min={key==="to"?draft.from:undefined} max={key==="from"?draft.to:undefined}
          onChange={e=>change(key,e.target.value)}/></label>)}
      {has("status") && <Select label={t("status")} value={draft.status} onChange={value=>change("status",value)} all={t("all")}
        options={(/directory/i.test(report.id)?["Active","Inactive"]:TICKET_STATUSES).map(status=>[status,t(status)])}/>}
      {has("priority") && <Select label={t("priority")} value={draft.priority} onChange={value=>change("priority",value)} all={t("all")}
        options={TICKET_PRIORITIES.map(priority=>[priority,t(priority)])}/>}
      {has("unitId") && <Result query={units}>{rows=><Select label={t("unitId")} value={draft.unitId} onChange={value=>change("unitId",value)}
        all={t("all")} options={rows.map(row=>[row.id,row.name])}/>}</Result>}
      <Button type="submit" disabled={action.pending}>{t("preview")}</Button>
    </form>
    {can("Reporting.Export") && query.isSuccess && <div className="actions no-print">{report.formats.filter(format=>["pdf","csv","xlsx","print"].includes(format)).map(format=>
      <Button key={format} variant="outline" disabled={exporting} onClick={()=>exportAs(format)}>{t(format)}</Button>)}</div>}
    <Result query={query}>{data=><>
      <div className="apart"><strong>{t("rows")}{" · "}{formatNumber(data.totalCount)}</strong>
        <div className="actions">{data.totals?.map(total=><bdi className="badge" key={total.label}>{total.label}{" "}{formatNumber(total.value)}</bdi>)}</div>
      </div>
      {data.rows.length ? <Table headers={report.columns.map(column=>column.label)}>
        {data.rows.map((row,index)=><tr key={index}>
          {row.map((value,i)=><td key={i}><bdi>{display(value,report.columns[i])}</bdi></td>)}</tr>)}
      </Table> : <Empty title={t("empty")}/>}
      <Pager page={page} total={data.totalCount} size={size} change={setPage}/>
    </>}</Result>
  </Panel>;
}
export function ReportsPage() {
  const {t,i18n} = useTranslation("reports");
  const list = useData(["reports","catalog",i18n.language],()=>listReports());
  const [search,setSearch] = useState("");
  const [selected,select] = useState("");
  return <>
    <EntityPageHeader icon={FileBarChart} title={t("title")}/>
    <div className="no-print"><EntitySearch value={search} onChange={setSearch} placeholder={t("search")}/></div>
    <Result query={list}>{reports=>{
      const visible = reports.filter(row=>(row.name+" "+row.description).toLowerCase().includes(search.trim().toLowerCase()));
      const active = visible.find(row=>row.id===selected) ?? visible[0];
      return active ? <>
        <div className="tabs no-print">{visible.map(row=><button type="button" key={row.id} aria-pressed={row.id===active.id}
          onClick={()=>select(row.id)}>{row.name}</button>)}</div>
        <Report report={active} key={active.id}/>
      </> : <Empty title={t("emptyCatalog")}/>;
    }}</Result>
  </>;
}
