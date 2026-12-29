import {useState} from "react";
import {useNavigate,Link,useSearchParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {UsersRound,Plus} from "lucide-react";
import {toast} from "sonner";
import {createGroup,listGroups} from "@/api/identity";
import {id} from "@/api/http";
import {useAccess} from "@/auth/use-auth";
import {useAction,useData,useDebounced} from "@/hooks/data";
import {Denied,Empty,Modal,Result,Table} from "@/components/shared";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
export function GroupsPage() {
  const {t} = useTranslation("identity");
  const can = useAccess();
  const navigate = useNavigate();
  const [params,setParams] = useSearchParams();
  const [search,type] = useState("");
  const term = useDebounced(search);
  const [draft,change] = useState({name:"",description:"",isDefault:false});
  const [show,open] = useState(false);
  const query = useData(["groups","list",term],()=>listGroups(term),can("Groups.View"));
  const action = useAction("groups");
  function close(){open(false);if(params.has("create"))setParams({},{replace:true});}
  if (!can("Groups.View")) return <Denied/>;
  return <>
    <EntityPageHeader icon={UsersRound} title={t("groupsList.title")} description={t("groupsList.description")}>
      {can("Groups.Create") && <Button onClick={()=>open(true)}><Plus/>{t("groupsList.newGroup")}</Button>}
    </EntityPageHeader>
    <EntitySearch value={search} onChange={type} placeholder={t("groupsList.searchPlaceholder")}/>
    <Result query={query}>{rows=>rows.length ? <Table headers={[t("groupsList.colGroup"),t("groupsList.colComposition"),t("groupsList.colFlags")]}>
      {rows.map(row=><tr key={row.id}>
        <td><Link to={"/identity/groups/"+id(row.id)} aria-label={t("groupsList.openAria",{name:row.name})}>{row.name}</Link><p>{row.description}</p></td>
        <td>{t("groupsList.member",{count:row.memberCount})}{" · "}{t("groupsList.role",{count:row.roleIds?.length ?? 0})}</td>
        <td>{row.isDefault && <Badge>{t("groupsList.default")}</Badge>} {row.isSystemGroup && <Badge>{t("groupsList.system")}</Badge>}</td>
      </tr>)}</Table> : <Empty title={t(search?"groupsList.emptyFoundTitle":"groupsList.emptyTitle")}
        body={t(search?"groupsList.emptySearchBodyTerm":"groupsList.emptyBody",{term})}/>}</Result>
    {can("Groups.Create") && (show || params.has("create")) && <Modal open title={t("groupsList.createTitle")}
      close={close} description={t("groupsList.createDescription")} locked={action.pending}>
      <form className="stack" onSubmit={event=>{
        event.preventDefault();
        if(draft.name.trim())void action.run(()=>createGroup({...draft,name:draft.name.trim(),roleIds:[]}),group=>{
          toast.success(t("groupsList.toastCreated"));close();change({name:"",description:"",isDefault:false});
          if(group?.id)void navigate("/identity/groups/"+id(group.id));
        });
      }}>
        <label className="field">{t("field.name")}<input required value={draft.name} placeholder={t("groupsList.namePlaceholder")}
          onChange={e=>change({...draft,name:e.target.value})}/></label>
        <label className="field">{t("field.description")}<textarea value={draft.description} placeholder={t("groupsList.descPlaceholder")}
          onChange={e=>change({...draft,description:e.target.value})}/></label>
        <label className="row"><input type="checkbox" checked={draft.isDefault} onChange={e=>change({...draft,isDefault:e.target.checked})}/>{t("groupsList.defaultLabel")}</label>
        <Button type="submit" disabled={!draft.name.trim() || action.pending}>{t("groupsList.createSubmit")}</Button>
      </form>
    </Modal>}
  </>;
}
