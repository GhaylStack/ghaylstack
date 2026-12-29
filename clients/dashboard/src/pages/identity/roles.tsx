import {useState} from "react";
import {Link,useNavigate,useSearchParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {KeyRound,Plus} from "lucide-react";
import {listRoles,upsertRole} from "@/api/identity";
import {id} from "@/api/http";
import {useAccess} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {Denied,Empty,Modal,Result,Table} from "@/components/shared";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Button} from "@/components/ui/button";
export function RolesPage(){
  const {t} = useTranslation("identity");
  const can = useAccess();
  const navigate = useNavigate();
  const [params,setParams] = useSearchParams();
  const [search,type] = useState("");
  const [creating,open] = useState(false);
  const [name,setName] = useState("");
  const [description,setDescription] = useState("");
  const roles = useData(["roles","list"],()=>listRoles(),can("Roles.View"));
  const action = useAction("roles");
  function close() {open(false);if(params.has("create"))setParams({},{replace:true});}
  if (!can("Roles.View")) return <Denied/>;
  return <>
    <EntityPageHeader title={t("rolesList.title")} description={t("rolesList.description")} icon={KeyRound}>
      {can("Roles.Create") && <Button onClick={()=>open(true)}><Plus/>{t("rolesList.newRole")}</Button>}
    </EntityPageHeader>
    <EntitySearch value={search} onChange={type} placeholder={t("rolesList.searchPlaceholder")}/>
    <Result query={roles}>{data=>{
      const rows = data.filter(role=>(role.name+" "+(role.description ?? "")).toLowerCase().includes(search.trim().toLowerCase()));
      return rows.length ?
        <Table headers={[t("rolesList.colName"),t("rolesList.colDescription"),t("rolesList.colPermissions")]}>
          {rows.map(role=><tr key={role.id}>
            <td><Link to={"/identity/roles/"+id(role.id)} aria-label={t("rolesList.openAria",{name:role.name})}>{role.name}</Link></td>
            <td>{role.description || t("rolesList.noDescription")}</td>
            <td>{role.permissions ? t("rolesList.perm",{count:role.permissions.length}) : "—"}</td>
          </tr>)}
        </Table> : <Empty title={t(search?"rolesList.emptyFoundTitle":"rolesList.emptyTitle")} body={t(search?"rolesList.emptySearchBody":"rolesList.emptyBody",{term:search})}/>;
    }}</Result>
    {can("Roles.Create") && (creating || params.has("create")) && <Modal open title={t("rolesList.createTitle")}
      description={t("rolesList.createDescription")} close={close} locked={action.pending}>
      <form className="stack" onSubmit={event=>{
        event.preventDefault();
        if(name.trim().length>=2) void action.run(()=>upsertRole({id:"",name:name.trim(),description:description.trim()}),role=>{
          close();toast.success(t("rolesList.toastCreated"));setName("");setDescription("");
          if(role?.id) void navigate("/identity/roles/"+id(role.id));
        });
      }}>
        <label className="field">{t("field.name")}<input required minLength={2} maxLength={64} value={name} placeholder={t("rolesList.namePlaceholder")} onChange={e=>setName(e.target.value)}/></label>
        <label className="field">{t("field.description")}<textarea maxLength={256} value={description} placeholder={t("rolesList.descPlaceholder")} onChange={e=>setDescription(e.target.value)}/></label>
        <Button type="submit" disabled={name.trim().length<2 || action.pending}>{t("rolesList.createSubmit")}</Button>
      </form>
    </Modal>}
  </>;
}
