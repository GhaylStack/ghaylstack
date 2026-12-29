import {useState} from "react";
import {useParams,useNavigate} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {getRoleWithPermissions,getPermissionsCatalog,upsertRole,updateRolePermissions,deleteRole,type RoleDto} from "@/api/identity";
import {groupPermissions} from "@/api/permissions-catalog";
import {useAccess,useAuth} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {Confirm,Denied,Empty,Panel,Result} from "@/components/shared";
import {EntityDetailBack,EntitySearch} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
function Permissions({role,locked}:{role:RoleDto;locked:boolean}) {
  const {t} = useTranslation("identity");
  const {refreshPermissions} = useAuth();
  const catalog = useData(["roles","catalog"],()=>getPermissionsCatalog());
  const action = useAction("roles","users");
  const [selected,choose] = useState(()=>new Set(role.permissions ?? []));
  const [term,type] = useState("");
  const [filter,setFilter] = useState("All");
  const [expand,toggle] = useState(true);
  const original = new Set(role.permissions ?? []);
  const modified = (name:string)=>selected.has(name)!==original.has(name);
  const count = Array.from(new Set([...selected,...original])).filter(modified).length;
  function update(keys:string[],enabled:boolean) {
    if(locked || action.pending)return;
    const next = new Set(selected);
    for (const key of keys) {if(enabled) next.add(key);else next.delete(key);}
    choose(next);
  }
  return <Panel title={t("roleDetail.permsTitle")} body={t("roleDetail.permsDescription")} action={
    <Badge variant={count?"warning":"success"}>{count?t("roleDetail.changed",{n:count}):t("roleDetail.allSaved")}</Badge>}>
    <Result query={catalog}>{rows=>{
      const mutable = rows.filter(item=>!item.isRoot);
      const visible = rows.filter(item=>{
        if(filter==="Enabled" && !selected.has(item.name))return false;
        if(filter==="Basic" && !item.isBasic)return false;
        if(filter==="Modified" && !modified(item.name))return false;
        return (item.name+" "+item.description+" "+item.resource).toLowerCase().includes(term.trim().toLowerCase());
      });
      const groups = groupPermissions(visible);
      return <>
        <div className="filters">
          <EntitySearch value={term} onChange={type} placeholder={t("roleDetail.searchPlaceholder")}/>
          <div className="tabs">{["All","Basic","Enabled","Modified"].map(name=>
            <button type="button" key={name} aria-pressed={name===filter} onClick={()=>setFilter(name)}>{t("roleDetail.filter"+name)}</button>)}</div>
        </div>
        <div className="actions">
          <Button variant="ghost" onClick={()=>toggle(!expand)}>{t(expand?"roleDetail.collapseAll":"roleDetail.expandAll")}</Button>
          {!locked && <>
            <Button variant="outline" onClick={()=>update(mutable.map(item=>item.name),true)}>{t("roleDetail.presetAll")}</Button>
            <Button variant="outline" onClick={()=>update(mutable.filter(item=>item.isBasic).map(item=>item.name),true)}>{t("roleDetail.presetBasic")}</Button>
            <Button variant="outline" onClick={()=>update(mutable.map(item=>item.name),false)}>{t("roleDetail.presetClear")}</Button>
          </>}
        </div>
        {!groups.length && <Empty title={t("roleDetail.noMatchTitle")} body={t("roleDetail.noMatchBody")}/>}
        {groups.map(group=>{
          const keys = group.permissions.filter(p=>!p.isRoot).map(p=>p.name);
          const all = keys.every(k=>selected.has(k));
          return <details open={expand} key={group.resource+"-"+expand}>
            <summary><strong>{group.resource}</strong> <small>{t("roleDetail.groupMatches",{count:group.permissions.length})}</small></summary>
            {!locked && !!keys.length && <Button size="sm" variant="soft" onClick={()=>update(keys,!all)}
              aria-label={t("roleDetail.toggleAllAria",{resource:group.resource})}>{t(all?"roleDetail.groupNone":"roleDetail.groupAll")}</Button>}
            <div className="tiles">{group.permissions.map(item=><label className="row choice" key={item.name}>
              <input type="checkbox" disabled={locked || item.isRoot || action.pending} checked={selected.has(item.name)}
                onChange={e=>update([item.name],e.target.checked)}/>
              <span className="vertical"><bdi>{item.name}</bdi><small>{item.description}</small></span>
              {item.isRoot && <Badge>{t("roleDetail.rootBadge")}</Badge>}
              {item.isBasic && <Badge>{t("roleDetail.basicBadge")}</Badge>}
            </label>)}</div>
          </details>;
        })}
      </>;
    }}</Result>
    {!locked && <div className="actions end">
      <Button variant="ghost" disabled={!count || action.pending} onClick={()=>choose(original)}>{t("roleDetail.discard")}</Button>
      <Button disabled={!count || action.pending} onClick={()=>void action.run(()=>updateRolePermissions(role.id,[...selected]),()=>{
        toast.success(t("roleDetail.toastSaved"));void refreshPermissions();
      })}>{t("roleDetail.saveChanges")}</Button>
    </div>}
  </Panel>;
}
function Editor({role}:{role:RoleDto}){
  const can = useAccess();
  const {t} = useTranslation("identity");
  const navigate = useNavigate();
  const action = useAction("roles");
  const [name,setName] = useState(role.name);
  const [description,describe] = useState(role.description ?? "");
  const [deleting,confirm] = useState(false);
  const system = /^(admin|basic|root)$/i.test(role.name);
  const locked = system || !can("Roles.Update") || !can("Roles.Create");
  return <>
    <div className="page-heading"><h1>{role.name}</h1>{system && <Badge>{t("roleDetail.system")}</Badge>}
      {!system && can("Roles.Delete") && <Button variant="destructive" onClick={()=>confirm(true)}>{t("roleDetail.deleteRole")}</Button>}</div>
    <Panel title={t("roleDetail.detailsTitle")} body={t("roleDetail.detailsDescription")}>
      <label className="field">{t("field.name")}<input required minLength={2} maxLength={64} disabled={locked} value={name} onChange={e=>setName(e.target.value)}/></label>
      <label className="field">{t("field.description")}<textarea maxLength={256} disabled={locked} value={description} onChange={e=>describe(e.target.value)}/></label>
      {!locked && <div><Button disabled={name.trim().length<2 || action.pending} onClick={()=>void action.run(()=>upsertRole({
        id:role.id,name:name.trim(),description:description.trim(),
      }),()=>toast.success(t("roleDetail.toastSaved")))}>{t("roleDetail.saveChanges")}</Button></div>}
    </Panel>
    <Permissions role={role} locked={system || !can("Roles.Update")}/>
    {deleting && !system && can("Roles.Delete") && <Confirm title={t("roleDetail.deleteTitle")} label={t("roleDetail.deleteConfirm")} close={()=>confirm(false)} pending={action.pending}
      act={()=>void action.run(()=>deleteRole(role.id),()=>{toast.success(t("roleDetail.toastDeleted"));void navigate("/identity/roles",{replace:true});})}>
      <p>{t("roleDetail.deleteBodyPre")} <bdi>{role.name}</bdi> {t("roleDetail.deleteBodyPost")}</p></Confirm>}
  </>;
}
export function RoleDetailPage(){
  const {roleId=""} = useParams();
  const {t} = useTranslation("identity");
  const can = useAccess();
  const role = useData(["roles","detail",roleId],()=>getRoleWithPermissions(roleId),can("Roles.View"));
  if (!can("Roles.View")) return <Denied/>;
  return <>
    <EntityDetailBack to="/identity/roles" label={t("roleDetail.back")}/>
    <Result query={role} missing={<Empty title={t("roleDetail.notFound")}/>}>{value=><Editor key={roleId} role={value}/>}</Result>
  </>;
}
