import {useState} from "react";
import {Link} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {Network} from "lucide-react";
import {type Capabilities,type Unit,type UnitType,type UnitPage} from "@/api/organizations";
import {id,params} from "@/api/http";
import {useDebounced,useFilters} from "@/hooks/data";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
import {Empty,Pager,Result,Select} from "@/components/shared";
import {UnitEditor,type Editor} from "./unit-editor";
import {flatUnits,localName,useOrganizations} from "./hooks";

function Units({rows,tree,types}:{rows:Unit[];tree:boolean;types:UnitType[]}) {
  const {t} = useTranslation("organizations");
  const list = flatUnits(rows);
  const ids = new Set(list.map(row=>row.id));
  if(!list.length)return <Empty title={t("empty")}/>;
  const item = (row:Unit)=><div className="record">
    <Link to={"/organizations/units/"+id(row.id)+"/details"}><bdi>{localName(row)}</bdi></Link>
    <small><bdi>{row.code}</bdi>{" · "}{localName(types.find(type=>type.id===row.typeId))}</small>
    <Badge variant={row.isActive?"success":"default"} className="push">{t(row.isActive?"active":"inactive")}</Badge>
  </div>;
  function nodes(parent:string|null):React.ReactNode {
    return <ul className="unit-tree">{list.filter(unit=>parent ? unit.parentId===parent : !unit.parentId || !ids.has(unit.parentId)).map(row=>
      <li key={row.id}>{item(row)}{list.some(child=>child.parentId===row.id) && nodes(row.id)}</li>)}</ul>;
  }
  return <div className="panel flush">{tree?nodes(null):list.map(row=><div key={row.id}>{item(row)}</div>)}</div>;
}
export function Structure({typesOnly}:{typesOnly:boolean}) {
  const {t} = useTranslation("organizations");
  const [tree,toggle] = useState(true);
  const [editor,edit] = useState<Editor>();
  const {filters,change,page,setPage} = useFilters({search:"",typeId:"",isActive:""});
  const search = useDebounced(filters.search);
  const types = useOrganizations<UnitType[]>("types");
  const caps = useOrganizations<Capabilities>("capabilities");
  const hierarchy = useOrganizations<Unit[]>("units/tree",tree && !typesOnly);
  const list = useOrganizations<UnitPage>("units"+params({...filters,search,pageNumber:page,pageSize:25}),!tree && !typesOnly);
  const manage = caps.data?.manageRoots;
  return <>
    <EntityPageHeader title={t(typesOnly?"types":"structure")} icon={Network}>
      <Button asChild variant="outline"><Link to={typesOnly?"/organizations":"/organizations/types"}>{t(typesOnly?"structure":"types")}</Link></Button>
      {manage && <Button disabled={!typesOnly && !types.data?.length} onClick={()=>edit({mode:typesOnly?"type":"unit"})}>
        {t(typesOnly?"newType":"newUnit")}</Button>}
    </EntityPageHeader>
    <Result query={types}>{options=>typesOnly ?
      options.length ? <div className="panel flush">{options.map(row=><div key={row.id} className="record">
        <strong>{localName(row)}</strong><small dir="auto">{localName(row)===row.name?row.arabicName:row.name}</small>
        {manage && <Button className="push" variant="outline" onClick={()=>edit({mode:"type",type:row})}>{t("edit")}</Button>}
      </div>)}</div>:<Empty title={t("empty")}/> :
      <>
        <div className="tabs"><button type="button" aria-pressed={tree} onClick={()=>toggle(true)}>{t("tree")}</button>
          <button type="button" aria-pressed={!tree} onClick={()=>toggle(false)}>{t("list")}</button></div>
        {tree ? <Result query={hierarchy}>{rows=><Units tree rows={rows} types={options}/>}</Result> : <>
          <div className="filters">
            <EntitySearch value={filters.search} onChange={search=>change({search})} placeholder={t("search")}/>
            <Select label={t("type")} value={filters.typeId} options={options.map(row=>[row.id,localName(row)])} onChange={typeId=>change({typeId})}/>
            <Select label={t("status")} value={filters.isActive} options={[["true",t("active")],["false",t("inactive")]]} onChange={isActive=>change({isActive})}/>
          </div>
          <Result query={list}>{data=><><Units rows={data.items} types={options} tree={false}/>
            <Pager page={page} size={25} total={data.totalCount} change={setPage}/></>}</Result>
        </>}
      </>}</Result>
    {manage && editor && <UnitEditor editor={editor} types={types.data ?? []} tree={hierarchy.data ?? []} close={()=>edit(undefined)}/>}
  </>;
}
