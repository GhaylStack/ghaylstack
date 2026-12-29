import {useState} from "react";
import {useSearchParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {FolderTree,Tags,Plus} from "lucide-react";
import {toast} from "sonner";
import * as api from "@/api/catalog";
import {useAccess} from "@/auth/use-auth";
import {useData,useAction,useDebounced,useFilters} from "@/hooks/data";
import {slugify,formatDate} from "@/lib/list-helpers";
import {httpAsset} from "@/lib/branding-assets";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Confirm,Empty,Modal,Pager,Result,Select,Table} from "@/components/shared";
import {Button} from "@/components/ui/button";
type Kind = "brand"|"category";
type RecordRow = api.BrandDto & api.CategoryDto;
function flatten(rows:api.CategoryTreeNodeDto[],skip?:string,depth=0):[string,string][] {
  return rows.filter(item=>item.id!==skip).flatMap(item=>[
    [item.id,"· ".repeat(depth)+item.name] as [string,string],...flatten(item.children ?? [],skip,depth+1),
  ]);
}
function Editor({kind,row,close,tree}:{kind:Kind;row?:RecordRow;close:()=>void;tree:api.CategoryTreeNodeDto[]}) {
  const {t} = useTranslation("catalog");
  const [name,type] = useState(row?.name ?? "");
  const [description,describe] = useState(row?.description ?? "");
  const [url,logo] = useState(row?.logoUrl ?? "");
  const [parent,select] = useState(row?.parentCategoryId ?? "");
  const action = useAction(kind==="brand"?"brands":"categories","products");
  const prefix = kind+"Editor."+(row?"edit":"add");
  const valid = !!name.trim() && (!url || !!httpAsset(url));
  return <Modal open title={t(prefix+"Title")} description={t(prefix+"Desc",{name:row?.name})} close={close} locked={action.pending}>
    <form className="stack" onSubmit={event=>{
      event.preventDefault();if(!valid)return;
      const common = {name:name.trim(),description:description.trim() || null};
      void action.run(async()=>{
        if(kind==="brand") {
          const input = {...common,logoUrl:url.trim() || null};
          return row ? api.updateBrand({brandId:row.id,...input}) : api.createBrand(input);
        }
        const input = {...common,parentCategoryId:parent || null};
        return row ? api.updateCategory({categoryId:row.id,...input}) : api.createCategory(input);
      },()=>{toast.success(t("toast."+kind+(row?"Updated":"Created")));close();});
    }}>
      <label className="field">{t("field.name")}<input required value={name} placeholder={t("placeholder."+kind+"Name")} onChange={e=>type(e.target.value)}/></label>
      <label className="field">{t("field.slug")}<input dir="ltr" readOnly value={slugify(name)}/><small>{t("hint.slug")}</small></label>
      <label className="field">{t("field.description")}<textarea value={description} placeholder={t("placeholder."+kind+"Description")}
        onChange={e=>describe(e.target.value)}/></label>
      {kind==="brand" ? <label className="field">{t("field.logoUrl")}<input type="url" value={url} dir="ltr"
        placeholder={t("placeholder.logoUrl")} onChange={e=>logo(e.target.value)} aria-invalid={!!url && !httpAsset(url)}/></label> :
        <Select label={t("field.parent")} all={t("placeholder.noParent")} value={parent} onChange={select} options={flatten(tree,row?.id)}/>}
      <div className="actions end"><Button variant="outline" onClick={close}>{t("action.cancel")}</Button>
        <Button type="submit" disabled={!valid || action.pending}>{t(row?"action.saveChanges":kind==="brand"?"action.addBrand":"action.addCategory")}</Button></div>
    </form>
  </Modal>;
}
function EditExisting({kind,selected,tree,close}:{kind:Kind;selected:string;tree:api.CategoryTreeNodeDto[];close:()=>void}){
  const data = useData<RecordRow>([kind==="brand"?"brands":"categories","item",selected],
    ()=>kind==="brand" ? api.getBrandById(selected) : api.getCategoryById(selected));
  return <Result query={data}>{row=><Editor kind={kind} row={row} tree={tree} close={close}/>}</Result>;
}
export function Collection({kind}:{kind:Kind}) {
  const {t} = useTranslation("catalog");
  const can = useAccess();
  const [params,setParams] = useSearchParams();
  const [editing,edit] = useState<string>();
  const [deleting,remove] = useState<RecordRow>();
  const brand = kind==="brand";
  const plural = brand?"brands":"categories";
  const resource = "Catalog."+(brand?"Brands":"Categories")+".";
  const size = brand?20:50;
  const {filters,change,page,setPage,reset} = useFilters<api.SearchCategoriesParams>({sortBy:"name",sortDir:"asc",search:params.get("search") || undefined});
  const term = useDebounced(filters.search);
  const query = {...filters,search:term,pageNumber:page,pageSize:size};
  const data = useData<api.PagedResponse<RecordRow>>([plural,"list",query],()=>brand ? api.searchBrands(query):api.searchCategories(query));
  const tree = useData(["categories","tree"],()=>api.getCategoryTree(),!brand);
  const action = useAction(plural,"products","trash");
  const create = can(resource+"Create");
  const update = can(resource+"Update");
  const parents = flatten(tree.data ?? []);
  function close(){edit(undefined);if(params.has("create")) setParams({},{replace:true});}
  return <>
    <EntityPageHeader title={t(plural+".title")} description={t(plural+".description")} icon={brand ? Tags:FolderTree}>
      {create && <Button onClick={()=>edit("")}><Plus/>{t(brand?"action.newBrand":"action.newCategory")}</Button>}
    </EntityPageHeader>
    {data.data && <strong aria-live="polite">{t(plural+".count",{count:data.data.totalCount})}</strong>}
    <div className="filters">
      <EntitySearch placeholder={t(plural+".searchPlaceholder")} value={filters.search ?? ""} onChange={search=>change({search})}/>
      {!brand && <Select label={t("field.parent")} options={parents} value={filters.parentCategoryId} onChange={parentCategoryId=>change({parentCategoryId})}/>}
      {["name","createdAtUtc"].map(sortBy=><Button variant={filters.sortBy===sortBy?"soft":"outline"} key={sortBy}
        onClick={()=>change({sortBy,sortDir:filters.sortBy===sortBy && filters.sortDir==="asc"?"desc":"asc"})}>
        {t(sortBy==="name"?"field.name":"col.created")} {filters.sortBy===sortBy && (filters.sortDir==="asc"?"↑":"↓")}</Button>)}
      <Button variant="ghost" onClick={reset}>{t("action.clearFilters")}</Button>
    </div>
    <Result query={data}>{result=><>
      {result.items.length ? <Table headers={[t("col."+kind),t("col.slug"),t("col.created"),t("action.edit")]}>
        {result.items.map(row=><tr key={row.id}>
          <td><div className="row">
            {brand && httpAsset(row.logoUrl) && <img width={36} height={36} loading="lazy" referrerPolicy="no-referrer" src={httpAsset(row.logoUrl)?.href} alt=""/>}
            <div><strong dir="auto">{row.name}</strong><p dir="auto">{row.description}</p>
              {!brand && <small>{row.parentCategoryId ? t("row.under",{name:parents.find(pair=>pair[0]===row.parentCategoryId)?.[1] || row.parentCategoryId}):t("row.root")}</small>}</div>
          </div></td>
          <td><code>{row.slug}</code></td><td><bdi>{formatDate(row.createdAtUtc)}</bdi></td>
          <td><div className="actions">
            {update && <Button variant="outline" aria-label={t(brand?"aria.editBrand":"aria.editCategory",{name:row.name})} onClick={()=>edit(row.id)}>{t("action.edit")}</Button>}
            {can(resource+"Delete") && <Button variant="ghost" className="danger" onClick={()=>remove(row)}>{t("action.delete")}</Button>}
          </div></td>
        </tr>)}
      </Table> : <Empty title={t("empty."+plural+(term?".searchTitle":".title"))} body={t("empty."+plural+(term?".searchBodyTerm":".body"),{term})}/>}
      <Pager page={page} total={result.totalCount} totalPages={result.totalPages} size={size} change={setPage}/>
    </>}</Result>
    {create && (editing==="" || params.has("create")) && <Editor kind={kind} close={close} tree={tree.data ?? []}/>}
    {editing && update && <EditExisting selected={editing} kind={kind} close={close} tree={tree.data ?? []}/>}
    {deleting && can(resource+"Delete") && <Confirm title={t("delete."+kind+"Title")} label={t("action.delete")} pending={action.pending} close={()=>remove(undefined)}
      act={()=>void action.run(()=>brand?api.deleteBrand(deleting.id):api.deleteCategory(deleting.id),()=>{
        toast.success(t("toast."+kind+"Deleted"));remove(undefined);
      })}><strong>{deleting.name}</strong><p>{t("delete."+kind+"Body")}</p></Confirm>}
  </>;
}
