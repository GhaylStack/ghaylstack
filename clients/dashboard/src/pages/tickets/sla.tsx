import {useState} from "react";
import {useTranslation} from "react-i18next";
import {getSlaMetrics,getSlaPolicies,getSlaUnits,getSlaHistory,saveSlaPolicy,TICKET_PRIORITIES,
  type SlaPolicy,type TicketDto,type PolicyInput,type TicketPriority} from "@/api/tickets";
import {useAccess} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {isArabic} from "@/lib/regional";
import {formatTimestamp,formatNumber} from "@/lib/list-helpers";
import {Modal,Panel,Result,Select,Empty} from "@/components/shared";
import {Button} from "@/components/ui/button";
import {UserPicker} from "@/components/identity/user-picker";

export function SlaMetricsPanel(){
  const {t} = useTranslation("tickets");
  const [open,setOpen] = useState(false);
  const metrics = useData(["tickets","metrics"],()=>getSlaMetrics(),open);
  return <section className="panel stack">
    <button type="button" className="apart" aria-expanded={open} onClick={()=>setOpen(!open)}>
      <strong>{t("sla.metrics")}</strong><span aria-hidden="true">{open ? "−":"+"}</span></button>
    {open && <Result query={metrics}>{data=><>
      <dl className="metrics">{(["covered","uncovered","responsesMet","responsesBreached","resolutionsMet","resolutionsBreached",
        "escalated","awaitingRecipient"] as const).map(key=><div className="metric" key={key}>
          <dt>{t("sla."+key)}</dt><dd><strong>{formatNumber(data[key])}</strong></dd></div>)}</dl>
      <small>{t("sla.asOf")} <bdi>{formatTimestamp(data.asOfUtc)}</bdi></small>
      <p>{t("sla.calculation")}</p>
    </>}</Result>}
  </section>;
}

export function TicketSlaDetail({ticket}:{ticket:TicketDto}) {
  const {t} = useTranslation("tickets");
  const history = useData(["tickets","history",ticket.id],()=>getSlaHistory(ticket.id),!!ticket.sla);
  const sla = ticket.sla;
  return <Panel title={t("sla.service")}>
    {!sla ? <p>{t("sla.noPolicy")}</p> : <>
      <small>{t("sla.version")} {sla.version}{" · "}{t("sla.unit")} <bdi>{sla.unitId}</bdi></small>
      {sla.targets.map(target=><section key={target.kind} className="stack">
        <h3 className="apart">{t("sla."+target.kind)}{" "}
          <span className={"badge tone-"+(target.status==="Breached"?"danger":target.status==="Met"?"success":"info")}>{t("sla."+target.status)}</span></h3>
        <dl className="facts">
          <dt>{t("sla.due")}</dt><dd><bdi>{formatTimestamp(target.dueAtUtc)}</bdi></dd>
          <dt>{t("sla.actual")}</dt><dd><bdi>{formatTimestamp(target.actualAtUtc)}</bdi></dd>
          {target.breachedAtUtc && <><dt>{t("sla.Breached")}</dt><dd><bdi>{formatTimestamp(target.breachedAtUtc)}</bdi></dd></>}
          {target.recipientId && <><dt>{t("sla.recipient")}</dt><dd><bdi>{target.recipientId}</bdi></dd></>}
        </dl>
        {target.escalation!=="None" && <small>{t("sla."+target.escalation)}</small>}
      </section>)}
      <h3>{t("sla.history")}</h3>
      <Result query={history}>{rows=><ol className="stack">{rows.map((item,index)=><li className="vertical" key={index}>
        <strong>{t("sla."+item.action)} {item.target && t("sla."+item.target)}</strong>
        <small><bdi>{formatTimestamp(item.atUtc)}</bdi></small>
        {item.actorId && <small>{t("sla.actor")} <bdi>{item.actorId}</bdi></small>}
        {item.recipientId && <small>{t("sla.recipient")} <bdi>{item.recipientId}</bdi></small>}
      </li>)}</ol>}</Result>
    </>}
  </Panel>;
}
function PolicyEditor({policy,close}:{policy:SlaPolicy|null;close:()=>void}) {
  const {t} = useTranslation("tickets");
  const units = useData(["tickets","sla-units"],()=>getSlaUnits());
  const action = useAction("tickets");
  const [draft,set] = useState<PolicyInput>({
    name:policy?.name ?? "",category:policy?.category ?? "",priority:policy?.priority ?? "Medium",
    unitId:policy?.unitId ?? "",expectedVersion:policy?.version ?? 0,active:policy?.active ?? true,
    firstResponseMinutes:policy?.firstResponseMinutes ?? 0,resolutionMinutes:policy?.resolutionMinutes ?? 0,
    escalate:policy?.escalate ?? false,fallbackUserId:policy?.fallbackUserId ?? null,
  });
  function patch(values:Partial<PolicyInput>){set(previous=>({...previous,...values}));}
  const valid = draft.name.trim() && draft.category.trim() && draft.unitId && draft.firstResponseMinutes>0 && draft.resolutionMinutes>0;
  return <Modal open close={close} locked={action.pending} title={t(policy?"sla.revise":"sla.newPolicy")}>
    <form className="stack" onSubmit={event=>{
      event.preventDefault();
      if (valid) void action.run(()=>saveSlaPolicy({...draft,name:draft.name.trim(),category:draft.category.trim()}),close);
    }}>
      <label className="field">{t("sla.name")}<input required value={draft.name} onChange={e=>patch({name:e.target.value})}/></label>
      <label className="field">{t("sla.category")}<input required readOnly={!!policy} value={draft.category} onChange={e=>patch({category:e.target.value})}/></label>
      <Select required disabled={!!policy} label={t("col.priority")} options={TICKET_PRIORITIES.map(priority=>[priority,t("priority."+priority)])}
        value={draft.priority} onChange={priority=>patch({priority:priority as TicketPriority})}/>
      <Result query={units}>{rows=><Select required label={t("sla.unit")} value={draft.unitId}
        options={rows.map(row=>[row.id,isArabic() && row.arabicName || row.name])} onChange={unitId=>patch({unitId})}/>}</Result>
      <div className="form-grid">
        {(["firstResponseMinutes","resolutionMinutes"] as const).map(key=><label className="field" key={key}>
          {t(key==="firstResponseMinutes"?"sla.responseMinutes":"sla.resolutionMinutes")}
          <input type="number" required min={1} step={1} value={draft[key] || ""} onChange={e=>patch({[key]:Number(e.target.value)})}/></label>)}
      </div>
      <label className="row"><input type="checkbox" checked={draft.active} onChange={e=>patch({active:e.target.checked})}/>{t("sla.active")}</label>
      <label className="row"><input type="checkbox" checked={draft.escalate} onChange={e=>patch({escalate:e.target.checked})}/>{t("sla.enableEscalation")}</label>
      <div className="field">{t("sla.fallback")}<UserPicker value={draft.fallbackUserId} onChange={fallbackUserId=>patch({fallbackUserId})}/></div>
      <Button type="submit" disabled={!valid || action.pending}>{t("sla.saveVersion")}</Button>
    </form>
  </Modal>;
}
export function PolicyManager() {
  const {t} = useTranslation("tickets");
  const can = useAccess();
  const permitted = can("Tickets.ManageSla");
  const [open,setOpen] = useState(false);
  const [target,edit] = useState<SlaPolicy|null>();
  const policies = useData(["tickets","sla-policies"],()=>getSlaPolicies(),permitted && open);
  if(!permitted) return null;
  return <section className="panel stack">
    <button type="button" className="apart" aria-expanded={open} onClick={()=>setOpen(!open)}>
      <strong>{t("sla.policies")}</strong><span aria-hidden="true">{open?"−":"+"}</span></button>
    {open && <>
      <div><Button onClick={()=>edit(null)}>{t("sla.newPolicy")}</Button></div>
      <Result query={policies}>{rows=>rows.length ? rows.map(row=><details open={row.current} key={row.id+"-"+row.version}>
        <summary>{row.name}{" · "}{t("sla.version")} {row.version}{" · "}{t(row.active?"sla.active":"sla.inactive")}</summary>
        <dl className="facts">
          <dt>{t("sla.category")}</dt><dd>{row.category}</dd><dt>{t("col.priority")}</dt><dd>{t("priority."+row.priority)}</dd>
          <dt>{t("sla.responseMinutes")}</dt><dd>{row.firstResponseMinutes}</dd><dt>{t("sla.resolutionMinutes")}</dt><dd>{row.resolutionMinutes}</dd>
          <dt>{t("sla.actor")}</dt><dd><bdi>{row.changedBy}</bdi> <bdi>{formatTimestamp(row.changedAtUtc)}</bdi></dd>
        </dl>
        {row.current && <Button variant="outline" onClick={()=>edit(row)}>{t("sla.revise")}</Button>}
      </details>):<Empty title={t("sla.empty")}/>}</Result>
    </>}
    {target!==undefined && <PolicyEditor policy={target} close={()=>edit(undefined)}/>}
  </section>;
}
