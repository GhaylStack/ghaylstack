import {useState,useEffect,useRef} from "react";
import {useTranslation} from "react-i18next";
import {type Assignment} from "@/api/organizations";
import {type UserDto} from "@/api/identity";
import {id as encode} from "@/api/http";
import {useAuth,useAccess} from "@/auth/use-auth";
import {formatTimestamp} from "@/lib/list-helpers";
import {useUserDisplay} from "@/lib/use-user-display";
import {UserPicker} from "@/components/identity/user-picker";
import {EntitySearch} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
import {Result,Panel,Empty,Confirm,Select,Modal} from "@/components/shared";
import {useOrganizations,useOrganizationWrite} from "./hooks";
import {period,closed,dateInput,grantLabels} from "./period";

type Props = {id:string;unitName:string;grants:boolean;active:boolean};
function scopeLabel(row:Assignment,grants:boolean) {
  return grants ? (row.includeDescendants?"descendants":"direct") : (row.isPrimary?"primary":"additional");
}
function Identity({userId}:{userId:string}) {
  const person = useUserDisplay(userId);
  return <div className="vertical"><bdi>{person.name}</bdi>{person.name!==userId && <small><bdi>{userId}</bdi></small>}</div>;
}
function Add({id,unitName,grants,path,close}:Props & {path:string;close:()=>void}) {
  const {t} = useTranslation("organizations");
  const {user} = useAuth();
  const can = useAccess();
  const write = useOrganizationWrite();
  const [person,select] = useState<UserDto|null>(null);
  const [permission,choose] = useState("");
  const [from,start] = useState(()=>dateInput(new Date()));
  const [until,end] = useState("");
  const [primary,setPrimary] = useState(false);
  const eligible = person?.isActive && person.id && (!grants || person.id!==user?.id);
  const permitted = !grants || (Object.hasOwn(grantLabels,permission) && can(permission));
  const valid = eligible && permitted && Number.isFinite(Date.parse(from)) && (!until || Date.parse(until)>Date.parse(from));
  return <Modal open title={t(grants?"grant":"assign")} description={unitName} close={close} locked={write.isPending}>
    <form className="stack" onSubmit={event=>{
      event.preventDefault();
      if (!valid || write.isPending) return;
      const body = {
        id,userId:person!.id,validFromUtc:new Date(from).toISOString(),validUntilUtc:until ? new Date(until).toISOString():null,
        ...(grants ? {permission,includeDescendants:primary}:{isPrimary:primary}),
      };
      write.mutate({path,body},{onSuccess:close});
    }}>
      <div className="field">{t("user")}
        <UserPicker value={person?.id ?? null} initialSelected={person} onChange={(_,user)=>select(user)} placeholder={t("findUser")}/>
      </div>
      {person && !eligible && <div role="alert" className="notice error">{t("ineligible")}</div>}
      {grants && <Select label={t("permission")} value={permission} required
        options={Object.entries(grantLabels).filter(([key])=>can(key)).map(([key,label])=>[key,t(label)])} onChange={choose}/>}
      <label className="row"><input type="checkbox" checked={primary} onChange={e=>setPrimary(e.target.checked)}/>{t(grants?"descendants":"primary")}</label>
      <label className="field">{t("start")}<input type="datetime-local" required value={from} onChange={e=>start(e.target.value)}/></label>
      <label className="field">{t("until")}<input type="datetime-local" value={until} min={from} onChange={e=>end(e.target.value)}/></label>
      <small>{t("periodHelp")} <bdi>{Intl.DateTimeFormat().resolvedOptions().timeZone}</bdi></small>
      <div className="actions end"><Button variant="ghost" onClick={close}>{t("cancel")}</Button>
        <Button type="submit" disabled={!valid || write.isPending}>{t("save")}</Button></div>
    </form>
  </Modal>;
}
export function Assignments({id,unitName,grants,active}:Props) {
  const {t} = useTranslation("organizations");
  const path = "units/"+encode(id)+"/"+(grants?"grants":"memberships");
  const data = useOrganizations<Assignment[]>(path);
  const write = useOrganizationWrite();
  const [now,time] = useState(Date.now);
  const [adding,open] = useState(false);
  const [target,select] = useState<Assignment>();
  const [status,filter] = useState("");
  const [scope,narrow] = useState("");
  const [term,type] = useState("");
  const [from,start] = useState("");
  const [until,end] = useState("");
  const lock = useRef(false);
  const heading = useRef<HTMLButtonElement>(null);
  useEffect(()=>{const tick=setInterval(()=>time(Date.now()),30000);return ()=>clearInterval(tick);},[]);
  const nameOf = (row:Assignment) => row.permission ? (grantLabels[row.permission] ? t(grantLabels[row.permission]):row.permission) : "";
  const matches = (row:Assignment)=>{
    const state = period(row,now);
    const stateFilter = state==="revoked" || state==="ended" ? "closed":state;
    if(status && status!==stateFilter && !(status==="current" && state==="expiring")) return false;
    if(scope && scope!==scopeLabel(row,grants))return false;
    if(from && row.validUntilUtc && Date.parse(row.validUntilUtc)<Date.parse(from+"T00:00:00"))return false;
    if(until && Date.parse(row.validFromUtc)>Date.parse(until+"T23:59:59.999"))return false;
    const text = [row.userId,row.permission,nameOf(row),t(scopeLabel(row,grants))].join(" ").toLowerCase();
    return text.includes(term.trim().toLowerCase());
  };
  const states = ["scheduled","current","expiring","expired","closed"];
  const scopes = grants ? ["direct","descendants"]:["primary","additional"];
  const finish = grants?"revoke":"end";
  function confirm() {
    if (!target || lock.current || write.isPending)return;
    const current = data.data?.find(row=>row.id===target.id);
    if (!current || closed(period(current,Date.now()))) {select(undefined);return;}
    lock.current=true;
    write.mutate({path:path+"/"+encode(current.id)+"/"+finish},{
      onSuccess:()=>{select(undefined);requestAnimationFrame(()=>heading.current?.focus());},
      onSettled:()=>{lock.current=false;},
    });
  }
  return <Panel title={t(grants?"grants":"memberships")} action={
    <Button ref={heading} disabled={!active} onClick={()=>open(true)}>{t(grants?"grant":"assign")}</Button>}>
    <div className="filters">
      <EntitySearch value={term} onChange={type} placeholder={t(grants?"findGrant":"findMember")}/>
      <Select label={t("period")} options={states.map(state=>[state,t(state==="closed" ? grants?"revoked":"ended":state)])} value={status} onChange={filter}/>
      <Select label={t(grants?"permission":"memberships")} options={scopes.map(name=>[name,t(name)])} value={scope} onChange={narrow}/>
      <label className="field">{t("start")}<input type="date" value={from} onChange={e=>start(e.target.value)}/></label>
      <label className="field">{t("until")}<input type="date" min={from} value={until} onChange={e=>end(e.target.value)}/></label>
    </div>
    <Result query={data}>{rows=>{
      const visible = rows.filter(matches).sort((a,b)=>{
        const earlier = period(a,now)==="expiring",later = period(b,now)==="expiring";
        return earlier && later ? Date.parse(a.validUntilUtc!)-Date.parse(b.validUntilUtc!) : Number(later)-Number(earlier);
      });
      return <>
        <small role="status">{t("showing",{number:visible.length,total:rows.length})}</small>
        {visible.length ? visible.map(row=>{
          const state = period(row,now);
          return <article className="record assignment" key={row.id}>
            <Identity userId={row.userId}/>
            <span>{nameOf(row)} {t(scopeLabel(row,grants))}</span>
            <small><bdi>{formatTimestamp(row.validFromUtc)}</bdi>{" – "}<bdi>{row.validUntilUtc ? formatTimestamp(row.validUntilUtc):t("noEnd")}</bdi></small>
            <Badge variant={closed(state)?"default":state==="expiring"?"warning":"success"}>{t(state)}</Badge>
            {!closed(state) && <Button variant="outline" disabled={write.isPending} onClick={()=>select(row)}>{t(finish)}</Button>}
          </article>;
        }) : <Empty title={t("empty")}/>}
      </>;
    }}</Result>
    {adding && active && <Add {...{id,unitName,grants,active,path}} close={()=>open(false)}/>}
    {target && <Confirm title={t(finish)} pending={write.isPending} close={()=>select(undefined)} act={confirm}>
      <p>{t(finish+"Help")}</p>
      <strong>{unitName}</strong><Identity userId={target.userId}/>
      <span>{nameOf(target)} {t(scopeLabel(target,grants))}</span>
      <span><bdi>{formatTimestamp(target.validFromUtc)}</bdi>{" – "}{target.validUntilUtc?formatTimestamp(target.validUntilUtc):t("noEnd")}</span>
    </Confirm>}
  </Panel>;
}
