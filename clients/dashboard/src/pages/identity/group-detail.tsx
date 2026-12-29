import {useState} from "react";
import {useNavigate,useParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {getGroupById,getGroupMembers,addUsersToGroup,deleteGroup,updateGroup,listRoles,removeUserFromGroup,type GroupDto,type UserDto} from "@/api/identity";
import {useAccess} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {userName} from "@/lib/use-user-display";
import {Denied,Empty,Modal,Result,Panel,Confirm} from "@/components/shared";
import {UserPicker} from "@/components/identity/user-picker";
import {EntityDetailBack} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";

function Members({group}:{group:GroupDto}) {
  const {t} = useTranslation("identity");
  const can = useAccess();
  const manage = can("Groups.ManageMembers");
  const action = useAction("groups","users");
  const query = useData(["groups","members",group.id],()=>getGroupMembers(group.id));
  const [people,choose] = useState<UserDto[]>([]);
  const [visible,open] = useState(false);
  return <Panel title={t("groupDetail.membersTitle")} body={t("groupDetail.membersDescription")} action={
    manage && can("Users.View") && <Button onClick={()=>open(true)}>{t("groupDetail.addMembers")}</Button>}>
    <Result query={query}>{rows=>rows.length ? rows.map(row=>
      <div key={row.userId} className="apart">
        <div className="vertical"><bdi>{[row.firstName,row.lastName].filter(Boolean).join(" ") || row.userName || row.userId}</bdi><small>{row.email}</small></div>
        {manage && <Button variant="outline" disabled={action.pending}
          onClick={()=>void action.run(()=>removeUserFromGroup(group.id,row.userId),()=>toast.success(t("groupDetail.toastMemberRemoved")))}>{t("groupDetail.remove")}</Button>}
      </div>) : <Empty title={t("groupDetail.noUsers")}/>}</Result>
    {visible && manage && can("Users.View") && <Modal open close={()=>open(false)} title={t("groupDetail.pickTitle")} description={t("groupDetail.pickDescription")} locked={action.pending}>
      <UserPicker value={null} placeholder={t("groupDetail.searchPlaceholder")} onChange={(id,user)=>{
        if(id && user && !people.some(row=>row.id===id))choose([...people,user]);
      }}/>
      <div className="stack">{people.map(user=><div key={user.id} className="apart"><bdi>{userName(user)}</bdi>
        <Button variant="ghost" onClick={()=>choose(people.filter(row=>row.id!==user.id))}>{t("groupDetail.remove")}</Button></div>)}</div>
      <Button disabled={!people.length || action.pending} onClick={()=>void action.run(()=>addUsersToGroup(group.id,people.map(user=>user.id!)),result=>{
        toast.success(t("groupDetail.toastAdded",{count:result.addedCount})+(result.alreadyMemberUserIds?.length ?
          t("groupDetail.toastAddedDupes",{count:result.alreadyMemberUserIds.length}):""));
        open(false);choose([]);
      })}>{t("groupDetail.addN",{count:people.length})}</Button>
    </Modal>}
  </Panel>;
}
function Details({group}:{group:GroupDto}) {
  const {t} = useTranslation("identity");
  const can = useAccess();
  const navigate = useNavigate();
  const query = useData(["roles","list"],()=>listRoles(),can("Roles.View"));
  const initial = {name:group.name,description:group.description ?? "",isDefault:group.isDefault,roleIds:group.roleIds ?? []};
  const [draft,set] = useState(initial);
  const [remove,confirm] = useState(false);
  const action = useAction("groups","users");
  const editable = can("Groups.Update") && !group.isSystemGroup;
  return <>
    <div className="page-heading">
      <h1>{group.name} {group.isSystemGroup && <Badge>{t("groupDetail.system")}</Badge>}</h1>
      {can("Groups.Delete") && !group.isSystemGroup && <Button variant="destructive" onClick={()=>confirm(true)}>{t("groupDetail.deleteGroup")}</Button>}
    </div>
    <Panel title={t("groupDetail.detailsTitle")} body={t("groupDetail.detailsDescription")}>
      <label className="field">{t("field.name")}<input value={draft.name} disabled={!editable} onChange={e=>set({...draft,name:e.target.value})}/></label>
      <label className="field">{t("field.description")}<textarea value={draft.description} disabled={!editable} onChange={e=>set({...draft,description:e.target.value})}/></label>
      <label className="row"><input type="checkbox" disabled={!editable} checked={draft.isDefault}
        onChange={e=>set({...draft,isDefault:e.target.checked})}/>{t("groupDetail.defaultLabel")}</label>
      <h3>{t("groupDetail.rolesAttached")}</h3>
      {query.data ? <div className="tiles">{query.data.map(role=><label className="row" key={role.id}>
        <input type="checkbox" disabled={!editable} checked={draft.roleIds.includes(role.id)} aria-label={t("groupDetail.attachAria",{name:role.name})}
          onChange={e=>set({...draft,roleIds:e.target.checked ? [...draft.roleIds,role.id] : draft.roleIds.filter(key=>key!==role.id)})}/>{role.name}</label>)}</div> :
        <p>{group.roleNames?.join(" · ") || "—"}</p>}
      {editable && <div className="actions end">
        <Button variant="ghost" onClick={()=>set(initial)}>{t("groupDetail.discard")}</Button>
        <Button disabled={!draft.name.trim() || action.pending || JSON.stringify(draft)===JSON.stringify(initial)}
          onClick={()=>void action.run(()=>updateGroup(group.id,{...draft,name:draft.name.trim()}),()=>toast.success(t("groupDetail.toastUpdated")))}>
          {t("groupDetail.saveChanges")}</Button>
      </div>}
    </Panel>
    <Members group={group}/>
    {remove && !group.isSystemGroup && can("Groups.Delete") && <Confirm title={t("groupDetail.deleteTitle")} label={t("groupDetail.deleteConfirm")} pending={action.pending} close={()=>confirm(false)}
      act={()=>void action.run(()=>deleteGroup(group.id),()=>{toast.success(t("groupDetail.toastDeleted"));void navigate("/identity/groups",{replace:true});})}>
      <p>{group.name} {t("groupDetail.deleteBodyPost")}</p></Confirm>}
  </>;
}
export function GroupDetailPage() {
  const {t} = useTranslation("identity");
  const {groupId=""} = useParams();
  const can = useAccess();
  const group = useData(["groups","detail",groupId],()=>getGroupById(groupId),can("Groups.View"));
  if (!can("Groups.View")) return <Denied/>;
  return <>
    <EntityDetailBack to="/identity/groups" label={t("groupDetail.back")}/>
    <Result query={group} missing={<Empty title={t("groupDetail.notFound")}/>}>{value=><Details key={groupId} group={value}/>}</Result>
  </>;
}
