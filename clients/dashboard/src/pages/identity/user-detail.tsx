import {useState} from "react";
import {useParams,useNavigate} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {
  getUserById,getUserRoles,assignUserRoles,toggleUserStatus,deleteUser,confirmUserEmail,resendUserConfirmationEmail,
  getUserSessionsAdmin,adminRevokeAllUserSessions,adminRevokeUserSession,type UserDto,type UserRoleDto,
} from "@/api/identity";
import {useAccess,useAuth} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {userName} from "@/lib/use-user-display";
import {formatTimestamp} from "@/lib/list-helpers";
import {Avatar} from "@/components/ui/avatar";
import {Badge} from "@/components/ui/badge";
import {Button} from "@/components/ui/button";
import {EntityDetailBack} from "@/components/list";
import {Confirm,Denied,Empty,Modal,Panel,Result} from "@/components/shared";

function Assignment({userId,initial}:{userId:string;initial:UserRoleDto[]}) {
  const {t} = useTranslation("identity");
  const can = useAccess();
  const [changes,set] = useState<Record<string,boolean>>({});
  const action = useAction("users");
  const changed = initial.filter(row=>row.roleId && Object.hasOwn(changes,row.roleId) && row.enabled!==changes[row.roleId]);
  const enabled = (row:UserRoleDto)=>row.roleId ? changes[row.roleId] ?? row.enabled : row.enabled;
  const manage = can("Users.ManageRoles");
  return <Panel title={t("roles.title")} body={t("roles.description")}>
    {initial.map(row=><label className="row" key={row.roleId}>
      <input type="checkbox" disabled={!manage || action.pending || !row.roleId} checked={enabled(row)}
        aria-label={t("roles.toggleAria",{name:row.roleName})} onChange={e=>set({...changes,[row.roleId!]:e.target.checked})}/>
      <span className="vertical"><bdi>{row.roleName || t("roles.untitled")}</bdi><small>{row.description}</small></span></label>)}
    {manage && <div className="actions end">
      <Button variant="ghost" disabled={!changed.length || action.pending} onClick={()=>set({})}>{t("roles.discard")}</Button>
      <Button disabled={!changed.length || action.pending} onClick={()=>void action.run(
        ()=>assignUserRoles(userId,initial.map(row=>({...row,enabled:enabled(row)}))),
        ()=>{set({});toast.success(t("roles.updated"),{description:t("roles.updatedDesc",{count:changed.length})});})}>{t("roles.save")}</Button>
    </div>}
  </Panel>;
}
function Sessions({userId,name}:{userId:string;name:string}) {
  const {t} = useTranslation("identity");
  const can = useAccess();
  const rows = useData(["sessions","user",userId],()=>getUserSessionsAdmin(userId));
  const action = useAction("sessions");
  const [all,open] = useState(false);
  const allowed = can("Sessions.RevokeAll");
  return <Panel title={t("sessions.title")}>
    <Result query={rows}>{data=><>
      <p>{t("sessions.summary",{active:data.filter(row=>row.isActive).length,total:data.length})}</p>
      {!data.length && <Empty title={t("sessions.empty")}/>}
      {data.map(row=><div className="apart" key={row.id}>
        <div className="vertical"><bdi>{row.browser || t("sessions.unknownBrowser")}{" · "}{row.operatingSystem || t("sessions.unknownOs")}{" · "}{row.ipAddress}</bdi>
          <small>{t("sessions.lastSeen",{date:formatTimestamp(row.lastActivityAt)})}</small></div>
        <Badge>{t(row.isActive?"sessions.badgeActive":"sessions.badgeEnded")}</Badge>
        {allowed && row.isActive && !row.isCurrentSession && <Button variant="outline" disabled={action.pending}
          onClick={()=>void action.run(()=>adminRevokeUserSession(userId,row.id),()=>toast.success(t("sessions.revoked")))}>{t("sessions.revoke")}</Button>}
      </div>)}
      {allowed && data.some(row=>row.isActive) && <Button variant="outline" onClick={()=>open(true)}>{t("sessions.revokeAll")}</Button>}
    </>}</Result>
    {all && allowed && <Confirm close={()=>open(false)} title={t("sessions.revokeAllTitle",{name})} pending={action.pending} label={t("sessions.revokeAll")}
      act={()=>void action.run(()=>adminRevokeAllUserSessions(userId),result=>{open(false);toast.success(t("sessions.revokedCount",{count:result.revokedCount}));})}>
      <p>{t("sessions.revokeAllDesc")}</p></Confirm>}
  </Panel>;
}
function Details({member}:{member:UserDto}) {
  const {t} = useTranslation("identity");
  const navigate = useNavigate();
  const can = useAccess();
  const {user,impersonation,beginImpersonation} = useAuth();
  const [modal,open] = useState<"status"|"delete"|"act">();
  const [reason,type] = useState("");
  const name = userName(member);
  const userId = member.id!;
  const peer = userId!==user?.id;
  const roles = useData(["users","roles",userId],()=>getUserRoles(userId));
  const action = useAction("users");
  const status = member.isActive ? "deactivate":"reactivate";
  const close = ()=>open(undefined);
  return <>
    <header className="page-heading">
      <div className="row"><Avatar name={name} src={member.imageUrl} size="lg"/>
        <div><h1><bdi>{name}</bdi></h1>
          {member.userName && <><bdi dir="ltr">@{member.userName}</bdi>{" · "}</>}<bdi>{member.email}</bdi></div></div>
      <div className="actions">
        {peer && can("Users.Impersonate") && <Button variant="outline" disabled={!!impersonation || !member.isActive}
          onClick={()=>open("act")}>{t("actions.impersonate")}</Button>}
        {peer && can("Users.Update") && <Button variant="outline" onClick={()=>open("status")}>{t("actions."+status)}</Button>}
        {peer && can("Users.Delete") && <Button variant="destructive" onClick={()=>open("delete")}>{t("actions.delete")}</Button>}
      </div>
    </header>
    <div className="columns">
      <Panel title={t("card.title")} body={t("card.description")}>
        <div className="actions"><Badge variant={member.isActive?"success":"default"}>{t(member.isActive?"badge.active":"badge.inactive")}</Badge>
          <Badge>{t(member.emailConfirmed?"badge.emailConfirmed":"badge.emailPending")}</Badge></div>
        <dl className="facts">
          {Object.entries({firstName:member.firstName,lastName:member.lastName,username:member.userName,email:member.email,phone:member.phoneNumber,id:userId})
            .map(([key,value])=><div className="fact" key={key}><dt>{t("field."+key)}</dt><dd><bdi>{value || "—"}</bdi></dd></div>)}
        </dl>
        {!member.emailConfirmed && can("Users.ConfirmEmail") && <div className="actions">
          <Button disabled={action.pending} onClick={()=>void action.run(()=>confirmUserEmail(userId),()=>toast.success(t("email.confirmed")))}>{t("actions.confirmEmail")}</Button>
          <Button disabled={action.pending} variant="outline" onClick={()=>void action.run(()=>resendUserConfirmationEmail(userId),()=>toast.success(t("email.resent")))}>{t("actions.resendConfirmation")}</Button>
        </div>}
      </Panel>
      <Result query={roles}>{rows=><Assignment userId={userId} initial={rows}/>}</Result>
    </div>
    {can("Sessions.ViewAll") && <Sessions userId={userId} name={name}/>}
    {modal==="status" && peer && can("Users.Update") && <Confirm title={t("status."+status+"Title")} label={t("actions."+status)} close={close} pending={action.pending}
      act={()=>void action.run(()=>toggleUserStatus(userId,!member.isActive),()=>{close();toast.success(t("status."+status+"d"));})}>
      <p>{t("status."+status+"Desc",{name})}</p></Confirm>}
    {modal==="delete" && peer && can("Users.Delete") && <Confirm title={t("delete.title")} label={t("delete.confirm")} close={close} pending={action.pending}
      act={()=>void action.run(()=>deleteUser(userId),()=>{toast.success(t("delete.deleted"));void navigate("/identity/users",{replace:true});})}>
      <p>{t("delete.descPre")} <bdi>{name}</bdi> {t("delete.descPost")}</p></Confirm>}
    {modal==="act" && peer && !impersonation && member.isActive && can("Users.Impersonate") && <Modal open title={t("impersonate.title",{name})} description={t("impersonate.description")} close={close} locked={action.pending}>
      <label className="field">{t("impersonate.reasonLabel")}<textarea value={reason} placeholder={t("impersonate.reasonPlaceholder")} onChange={e=>type(e.target.value)}/></label>
      <Button disabled={action.pending || !user?.tenant} onClick={()=>void action.run(async()=>{
        await beginImpersonation({targetUserId:userId,targetTenantId:user!.tenant!,reason:reason.trim() || undefined});
        void navigate("/",{replace:true});
      })}>{t("impersonate.start")}</Button>
    </Modal>}
  </>;
}
export function UserDetailPage() {
  const {userId=""} = useParams();
  const can = useAccess();
  const {t} = useTranslation("identity");
  const detail = useData(["users","detail",userId],()=>getUserById(userId),can("Users.View"));
  if (!can("Users.View")) return <Denied/>;
  return <>
    <EntityDetailBack to="/identity/users" label={t("backToUsers")}/>
    <Result query={detail} missing={<Empty title={t("notFound")}/>}>{member=><Details key={userId} member={member}/>}</Result>
  </>;
}
