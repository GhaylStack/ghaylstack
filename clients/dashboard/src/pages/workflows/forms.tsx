import {useState} from "react";
import {useTranslation} from "react-i18next";
import {type Definition,type Step} from "@/api/workflows";
import {listRoles} from "@/api/identity";
import {useAccess,useAuth} from "@/auth/use-auth";
import {useData} from "@/hooks/data";
import {isArabic} from "@/lib/regional";
import {Modal,Select,Result} from "@/components/shared";
import {UserPicker} from "@/components/identity/user-picker";
import {Button} from "@/components/ui/button";
import {dateInput} from "../organizations/period";
import {useWorkflow,useWorkflowWrite} from "./hooks";

type Unit = {id:string;name:string;arabicName?:string|null};
export function Choice({label,value,options,change}:{label:string;value:string;options:{id:string;name:string}[];change:(id:string)=>void}) {
  const {t}=useTranslation("workflows");
  return <Select label={label} value={value} onChange={change} required all={t("select")}
    options={options.map(item=>[item.id,item.name])}/>;
}
function unitNames(rows:Unit[]) {
  return rows.map(row=>({id:row.id,name:isArabic() && row.arabicName || row.name}));
}
const emptyStep = ():Step=>({name:"",assigneeKind:"User",targetId:""});
export function PathEditor({initial,close}:{initial?:Definition;close:()=>void}) {
  const {t} = useTranslation("workflows");
  const can = useAccess();
  const [name,setName] = useState(initial?.name ?? "");
  const [unitId,choose] = useState(initial?.unitId ?? "");
  const [preventSelfApproval,prevent] = useState(initial?.preventSelfApproval ?? true);
  const [steps,update] = useState<Step[]>(()=>initial?.steps.map(step=>({...step})) ?? [emptyStep()]);
  const units = useWorkflow<Unit[]>("units?permission=Permissions.Workflows.ManageDefinitions");
  const roles = useData(["roles","list"],()=>listRoles(),steps.some(row=>row.assigneeKind==="Role") && can("Roles.View"));
  const write = useWorkflowWrite();
  const valid = name.trim() && unitId && steps.length>0 && steps.every(row=>row.name.trim() && row.targetId);
  function change(index:number,patch:Partial<Step>) {
    update(previous=>previous.map((row,i)=>i===index?{...row,...patch}:row));
  }
  return <Modal open close={close} locked={write.isPending} title={t(initial?"newVersion":"newPath")} className="wider">
    <form className="stack" onSubmit={event=>{
      event.preventDefault();if(!valid || write.isPending) return;
      write.mutate({path:"definitions",body:{
        name:name.trim(),familyId:initial?.familyId ?? null,unitId,preventSelfApproval,
        steps:steps.map(row=>({name:row.name.trim(),assigneeKind:row.assigneeKind,targetId:row.targetId})),
      }},{onSuccess:close});
    }}>
      <label className="field">{t("name")}<input required value={name} onChange={e=>setName(e.target.value)}/></label>
      <Result query={units}>{rows=><Choice label={t("unit")} value={unitId} change={choose} options={unitNames(rows)}/>}</Result>
      <label className="row"><input type="checkbox" checked={preventSelfApproval} onChange={e=>prevent(e.target.checked)}/>{t("self")}</label>
      {steps.map((step,index)=><fieldset className="panel stack" key={index}>
        <legend>{t("step")} {index+1}</legend>
        <label className="field">{t("stepName")}<input required value={step.name} onChange={e=>change(index,{name:e.target.value})}/></label>
        <label className="field">{t("assignee")}<select value={step.assigneeKind}
          onChange={e=>change(index,{assigneeKind:e.target.value as Step["assigneeKind"],targetId:""})}>
          {["User","Role","Unit"].map(kind=><option value={kind} key={kind}>{t(kind)}</option>)}</select></label>
        {step.assigneeKind==="User" ? <div className="field">{t("target")}
            <UserPicker value={step.targetId || null} onChange={target=>change(index,{targetId:target || ""})}/></div> :
          <Choice label={t("target")} value={step.targetId} options={step.assigneeKind==="Role"?roles.data ?? []:unitNames(units.data ?? [])}
            change={targetId=>change(index,{targetId})}/>}
        <div className="actions">
          <Button variant="ghost" onClick={()=>update(steps.filter((_,i)=>i!==index))}>{t("remove")}</Button>
          {index>0 && <Button variant="outline" onClick={()=>{
            const reordered=[...steps];[reordered[index-1],reordered[index]]=[reordered[index],reordered[index-1]];update(reordered);
          }}>{"↑ "}{t("step")} {index}</Button>}
        </div>
      </fieldset>)}
      <div className="actions end">
        <Button variant="outline" onClick={()=>update([...steps,emptyStep()])}>{t("addStep")}</Button>
        <Button type="submit" disabled={!valid || write.isPending}>{t("save")}</Button>
      </div>
    </form>
  </Modal>;
}

export function GrantForm({close}:{close:()=>void}) {
  const {t} = useTranslation("workflows");
  const {user} = useAuth();
  const [unitId,choose] = useState("");
  const [delegateId,pick] = useState<string|null>(null);
  const [start,setStart] = useState(()=>dateInput(new Date()));
  const [end,setEnd] = useState("");
  const units = useWorkflow<Unit[]>("units?permission=Permissions.Workflows.Delegate");
  const write = useWorkflowWrite();
  const valid = unitId && delegateId && delegateId!==user?.id && start && end && Date.parse(start)<Date.parse(end);
  return <Modal open title={t("grant")} close={close} locked={write.isPending}>
    <form className="stack" onSubmit={event=>{
      event.preventDefault();if(!valid || write.isPending)return;
      write.mutate({path:"delegations",body:{
        unitId,delegateId,permission:"Permissions.Workflows.Approve",startsAt:new Date(start).toISOString(),endsAt:new Date(end).toISOString(),
      }},{onSuccess:close});
    }}>
      <Result query={units}>{rows=><Choice label={t("unit")} value={unitId} change={choose} options={unitNames(rows)}/>}</Result>
      <div className="field">{t("delegate")}<UserPicker value={delegateId} onChange={pick}/></div>
      <label className="field">{t("start")}<input type="datetime-local" required value={start} onChange={e=>setStart(e.target.value)}/></label>
      <label className="field">{t("end")}<input type="datetime-local" required min={start} value={end} onChange={e=>setEnd(e.target.value)}/></label>
      <Button type="submit" disabled={!valid || write.isPending}>{t("grant")}</Button>
    </form>
  </Modal>;
}
