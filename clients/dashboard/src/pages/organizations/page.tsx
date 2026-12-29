import {useState} from "react";
import {NavLink,useLocation,useParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import type {Capabilities,Unit,UnitType,Change} from "@/api/organizations";
import {id,params} from "@/api/http";
import {useAccess} from "@/auth/use-auth";
import {formatTimestamp} from "@/lib/list-helpers";
import {EntityDetailBack} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
import {Empty,Panel,Result} from "@/components/shared";
import {Structure} from "./structure";
import {Assignments} from "./assignments";
import {UnitEditor,type Editor} from "./unit-editor";
import {localName,useOrganizations,useOrganizationWrite} from "./hooks";

function Detail({unitId,section}:{unitId:string;section:string}) {
  const {t} = useTranslation("organizations");
  const [editor,edit] = useState<Editor>();
  const path = "units/"+id(unitId);
  const unit = useOrganizations<Unit>(path);
  const caps = useOrganizations<Capabilities>("capabilities"+params({unitId}));
  const types = useOrganizations<UnitType[]>("types",section==="details");
  const history = useOrganizations<Change[]>(path+"/history",section==="history" && !!unit.data && !!caps.data);
  const tree = useOrganizations<Unit[]>("units/tree",editor?.mode==="move" && !!caps.data?.manageRoots);
  const write = useOrganizationWrite();
  return <>
    <EntityDetailBack to="/organizations" label={t("structure")}/>
    <Result query={unit}>{row=><Result query={caps}>{rights=>{
      const tabs = ["details",...(rights.manageMembers?["memberships"]:[]),...(rights.manageGrants?["grants"]:[]),"history"];
      return <>
        <div className="page-heading"><h1>{localName(row)} <Badge variant={row.isActive?"success":"default"}>{t(row.isActive?"active":"inactive")}</Badge></h1></div>
        <nav className="tabs">{tabs.map(tab=><NavLink key={tab} to={"/organizations/"+path+"/"+tab}>{t(tab)}</NavLink>)}</nav>
        {!tabs.includes(section) ? <div className="notice error" role="alert">{t("forbidden")}</div> :
         section==="details" ? <Panel title={t("details")}>
           <dl className="facts">
             {Object.entries({name:row.name,arabicName:row.arabicName,code:row.code,description:row.description,type:localName(types.data?.find(v=>v.id===row.typeId)),
               parent:row.parentId || t("root"),sort:String(row.sortOrder)}).map(([key,value])=><div className="fact" key={key}><dt>{t(key)}</dt><dd><bdi>{value || "—"}</bdi></dd></div>)}
           </dl>
           {rights.manageHierarchy && <div className="actions">
             <Button disabled={!types.data?.length} onClick={()=>edit({mode:"unit",unit:row})}>{t("edit")}</Button>
             {row.isActive && <Button variant="outline" disabled={!types.data?.length} onClick={()=>edit({mode:"unit",parentId:unitId})}>{t("newChild")}</Button>}
             {rights.manageRoots && <Button variant="outline" onClick={()=>edit({mode:"move",unit:row})}>{t("move")}</Button>}
             <Button variant="outline" disabled={write.isPending}
               onClick={()=>write.mutate({method:"PUT",path:path+"/activity",body:{id:unitId,isActive:!row.isActive}})}>
               {t(row.isActive?"deactivate":"activate")}</Button>
           </div>}
           {editor && rights.manageHierarchy && (editor.mode!=="move" ?
             <UnitEditor editor={editor} types={types.data ?? []} tree={[]} close={()=>edit(undefined)}/> :
             rights.manageRoots && <Result query={tree}>{rows=><UnitEditor editor={editor} types={types.data ?? []} tree={rows} close={()=>edit(undefined)}/>}</Result>)}
         </Panel> :
         section==="history" ? <Result query={history}>{rows=>rows.length ? rows.map(item=>
           <div className="panel apart" key={item.id}><strong>{t(item.action)}</strong>
             {item.action==="Moved" && <small><bdi>{item.previousParentId || t("root")}</bdi>{" → "}<bdi>{item.newParentId || t("root")}</bdi></small>}
             <span>{t("by")} <bdi>{item.createdBy}</bdi></span><bdi>{formatTimestamp(item.createdOnUtc)}</bdi></div>) :
           <Empty title={t("empty")}/>}</Result> :
         <Assignments key={section} id={row.id} unitName={localName(row)} grants={section==="grants"} active={row.isActive}/>}
      </>;
    }}</Result>}</Result>
  </>;
}
export function OrganizationsPage() {
  const {unitId,section} = useParams();
  const {pathname} = useLocation();
  const can = useAccess();
  const {t} = useTranslation("organizations");
  if(!can("Organizations.View")) return <div role="alert">{t("forbidden")}</div>;
  return unitId ? <Detail unitId={unitId} section={section || "details"} key={unitId+section}/> :
    <Structure typesOnly={pathname.replace(/\/$/,"").endsWith("/types")} key={pathname}/>;
}
