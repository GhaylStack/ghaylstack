import {useState} from "react";
import {useNavigate} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {Trash2} from "lucide-react";
import {toast} from "sonner";
import * as catalog from "@/api/catalog";
import {listTrashedTickets,restoreTicket} from "@/api/tickets";
import {listTrashedFiles,restoreFile} from "@/api/files";
import {TRASH_TAB_PERMISSIONS,type TrashTabKey} from "@/lib/trash-permissions";
import {useAccess} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {formatTimestamp} from "@/lib/list-helpers";
import {Confirm,Empty,Pager,Result,Table} from "@/components/shared";
import {EntityPageHeader} from "@/components/list";
import {Button} from "@/components/ui/button";
type Row = {id:string;name?:string;title?:string;originalFileName?:string;deletedOnUtc?:string|null;deletedBy?:string|null};
const reads:Record<TrashTabKey,(page:number,size:number)=>Promise<catalog.PagedResponse<Row>>> = {
  products:catalog.listTrashedProducts,brands:catalog.listTrashedBrands,categories:catalog.listTrashedCategories,
  tickets:listTrashedTickets,files:listTrashedFiles,
};
const restores:Record<TrashTabKey,(id:string)=>Promise<unknown>> = {
  products:catalog.restoreProduct,brands:catalog.restoreBrand,categories:catalog.restoreCategory,tickets:restoreTicket,files:restoreFile,
};
const label = (item:Row)=>item.name || item.originalFileName || item.title || item.id;
function Items({tab}:{tab:TrashTabKey}) {
  const {t} = useTranslation("system");
  const [page,setPage] = useState(1);
  const navigate = useNavigate();
  const destinations = {
    products:["/catalog/products","Catalog.Products.View"],
    categories:["/catalog/categories","Catalog.Categories.View"],
    brands:["/catalog/brands","Catalog.Brands.View"],
    tickets:["/tickets","Tickets.View"],
    files:["/files","Files.Upload"],
  } as const;
  const [destination,view] = destinations[tab];
  const [selected,select] = useState<Row>();
  const data = useData(["trash",tab,page],()=>reads[tab](page,20));
  const action = useAction("trash",tab);
  const can = useAccess();
  const allowed = tab!=="files" || can("Files.Restore");
  const entity = t("trash.entitySingular."+tab);
  const plural = t("trash.entityPlural."+tab);
  return <>
    <Result query={data}>{result=><>
      <strong aria-live="polite">{t("trash.count",{n:result.totalCount,entity:plural})}</strong>
      {result.items.length ? <Table headers={["entity","deletedAt","deletedBy","actions"].map(name=>t("trash.col."+name))}>
        {result.items.map(row=><tr key={row.id}>
          <td dir="auto">{label(row)}</td><td><bdi>{formatTimestamp(row.deletedOnUtc)}</bdi></td><td><bdi>{row.deletedBy || "—"}</bdi></td>
          <td>{allowed && <Button variant="outline" onClick={()=>select(row)}>{t("trash.action.restore")}</Button>}</td>
        </tr>)}
      </Table> : <Empty title={t("trash.emptyTitle",{entity:plural})} body={t("trash.emptyBody",{entity:plural})}
        action={<Button variant="outline" disabled={!can(view)} onClick={()=>void navigate(destination)}>
          {t("trash.backTo",{entity:plural})}</Button>}/>}
      <Pager page={page} total={result.totalCount} totalPages={result.totalPages} change={setPage}/>
    </>}</Result>
    {selected && allowed && <Confirm title={t("trash.restore.title",{entity})} label={t("trash.restore.confirm",{entity})} close={()=>select(undefined)}
      pending={action.pending} act={()=>void action.run(()=>restores[tab](selected.id),()=>{
        select(undefined);toast.success(t("trash.toast."+tab));
      })}><p><bdi>{label(selected)}</bdi> {t("trash.restore.body",{entity:plural})}</p></Confirm>}
  </>;
}
export function TrashPage(){
  const {t} = useTranslation("system");
  const can = useAccess();
  const tabs = (Object.keys(TRASH_TAB_PERMISSIONS) as TrashTabKey[]).filter(key=>can(TRASH_TAB_PERMISSIONS[key]));
  const [active,choose] = useState<TrashTabKey>();
  const tab = active && tabs.includes(active) ? active : tabs[0];
  return <>
    <EntityPageHeader title={t("trash.title")} description={t("trash.description")} icon={Trash2}/>
    {tab ? <>
      <nav className="tabs" aria-label={t("trash.sections")}>
        {tabs.map(key=><button key={key} type="button" aria-pressed={tab===key} onClick={()=>choose(key)}>{t("trash.tab."+key)}</button>)}
      </nav>
      <Items key={tab} tab={tab}/>
    </> : <Empty title={t("trash.noAccessTitle")} body={t("trash.noAccessBody")}/>}
  </>;
}
