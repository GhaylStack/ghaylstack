import {useState} from "react";
import {Link,useNavigate,useSearchParams} from "react-router-dom";
import {Users,Plus} from "lucide-react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {searchUsers,listRoles,registerUser,type SearchUsersParams} from "@/api/identity";
import {id} from "@/api/http";
import {useAccess} from "@/auth/use-auth";
import {useAction,useData,useDebounced,useFilters} from "@/hooks/data";
import {userName} from "@/lib/use-user-display";
import {normalizePhone,phonePlaceholder,validPhone} from "@/lib/regional";
import {Avatar} from "@/components/ui/avatar";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
import {Password} from "@/components/auth/password";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Denied,Empty,Modal,Pager,Result,Select,Table} from "@/components/shared";

function Register({close}:{close:()=>void}) {
  const {t} = useTranslation("identity");
  const navigate = useNavigate();
  const [draft,setDraft] = useState({firstName:"",lastName:"",userName:"",email:"",phoneNumber:"",password:"",confirmPassword:""});
  const action = useAction("users");
  const valid = validPhone(draft.phoneNumber) && /^[A-Za-z][A-Za-z0-9._-]{2,31}$/.test(draft.userName.trim()) && draft.email.trim() &&
    draft.password.length>=8 && draft.password===draft.confirmPassword && draft.firstName.trim() && draft.lastName.trim();
  return <Modal open close={close} title={t("usersList.registerTitle")} description={t("usersList.registerDescription")} locked={action.pending}>
    <form className="stack" onSubmit={event=>{
      event.preventDefault();
      if(!valid) return;
      void action.run(()=>registerUser({...draft,firstName:draft.firstName.trim(),lastName:draft.lastName.trim(),
        userName:draft.userName.trim(),email:draft.email.trim(),phoneNumber:normalizePhone(draft.phoneNumber)}),result=>{
        toast.success(t("usersList.toastRegistered"));close();
        if(result.userId) void navigate("/identity/users/"+id(result.userId));
      });
    }}>
      <div className="form-grid">
        {(["firstName","lastName","userName","email"] as const).map(key=><label className="field" key={key}>
          {t("field."+(key==="userName"?"username":key))}
          <input id={key} required dir={key==="email" || key==="userName"?"ltr":"auto"} value={draft[key]} type={key==="email"?"email":"text"}
            maxLength={key==="email"?undefined:key==="userName"?32:64}
            placeholder={key==="userName"?t("usersList.usernamePlaceholder"):undefined}
            onChange={e=>setDraft({...draft,[key]:e.target.value})}/>
          {key==="userName" && <small>{t("usersList.usernameHint")}</small>}</label>)}
      </div>
      <label className="field">{t("field.phone")}<input type="tel" dir="ltr" value={draft.phoneNumber} aria-invalid={!validPhone(draft.phoneNumber)}
        placeholder={phonePlaceholder()} onChange={e=>setDraft({...draft,phoneNumber:e.target.value})}/>
        <small>{t(validPhone(draft.phoneNumber)?"common:regional.phoneHint":"common:regional.phoneInvalid")}</small></label>
      <Password id="password" autoComplete="new-password" label={t("field.password")} value={draft.password} minLength={8} required
        onChange={e=>setDraft({...draft,password:e.target.value})}/>
      <Password id="confirmPassword" autoComplete="new-password" label={t("field.confirm")} value={draft.confirmPassword} minLength={8} required
        onChange={e=>setDraft({...draft,confirmPassword:e.target.value})}/>
      {draft.confirmPassword && draft.password!==draft.confirmPassword && <small role="alert">{t("usersList.confirmMismatch")}</small>}
      <div className="actions end"><Button variant="outline" onClick={close}>{t("cancel")}</Button>
        <Button type="submit" disabled={!valid || action.pending}>{t(action.pending?"usersList.registering":"usersList.registerSubmit")}</Button></div>
    </form>
  </Modal>;
}
export function UsersPage(){
  const {t} = useTranslation("identity");
  const can = useAccess();
  const [params,setParams] = useSearchParams();
  const [register,open] = useState(false);
  const {filters,change,page,setPage,reset} = useFilters<SearchUsersParams>({});
  const search = useDebounced(filters.search);
  const query = {...filters,search,pageNumber:page,pageSize:20};
  const users = useData(["users","list",query],()=>searchUsers(query),can("Users.View"));
  const roles = useData(["roles","list"],()=>listRoles(),can("Roles.View") && can("Users.View"));
  if(!can("Users.View")) return <Denied/>;
  return <>
    <EntityPageHeader icon={Users} title={t("usersList.title")} description={t("usersList.description")} total={users.data?.totalCount} unit="user">
      {can("Users.Create") && <Button onClick={()=>open(true)}><Plus/>{t("usersList.registerUser")}</Button>}
    </EntityPageHeader>
    <div className="filters">
      <EntitySearch value={filters.search ?? ""} placeholder={t("usersList.searchPlaceholder")} onChange={search=>change({search})}/>
      <Select label={t("usersList.filterAccountStatus")} value={filters.isActive?.toString()} options={[["true",t("usersList.filterActive")],["false",t("usersList.filterInactive")]]}
        onChange={value=>change({isActive:value?value==="true":null})}/>
      <Select label={t("usersList.filterEmailStatus")} value={filters.emailConfirmed?.toString()} options={[["true",t("usersList.filterConfirmed")],["false",t("usersList.filterPending")]]}
        onChange={value=>change({emailConfirmed:value?value==="true":null})}/>
      {roles.data && <Select label={t("usersList.filterRole")} value={filters.roleId} options={roles.data.map(role=>[role.id,role.name])}
        onChange={roleId=>change({roleId})}/>}
      <Button variant="ghost" onClick={reset}>{t("usersList.clearFilters")}</Button>
    </div>
    <Result query={users}>{data=><>
      {data.items.length ? <Table headers={[t("usersList.colName"),t("usersList.colUsername"),t("field.email"),t("usersList.colStatus")]}>
        {data.items.map(row=><tr key={row.id || row.userName}>
          <td><Link className="row" to={"/identity/users/"+id(row.id!)} aria-label={t("usersList.openAria",{name:userName(row)})}>
            <Avatar size="sm" name={userName(row)} src={row.imageUrl}/><bdi>{userName(row)}</bdi></Link></td>
          <td><bdi>{row.userName}</bdi></td><td><bdi>{row.email || t("usersList.noEmail")}</bdi></td>
          <td><div className="actions"><Badge variant={row.isActive?"success":"default"}>{t(row.isActive?"badge.active":"badge.inactive")}</Badge>
            <Badge variant={row.emailConfirmed?"info":"warning"}>{t(row.emailConfirmed?"usersList.badgeConfirmed":"usersList.badgePending")}</Badge></div></td>
        </tr>)}
      </Table> : <Empty title={t(search?"usersList.emptyFoundTitle":"usersList.emptyTitle")} body={t(search?"usersList.emptySearchBodyTerm":"usersList.emptyBody",{term:search})}/>}
      <Pager total={data.totalCount} page={page} change={setPage}/>
    </>}</Result>
    {can("Users.Create") && (register || params.has("create")) && <Register close={()=>{open(false);if(params.has("create"))setParams({},{replace:true});}}/>}
  </>;
}
