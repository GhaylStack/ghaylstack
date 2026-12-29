import type { Unit, UnitType } from "@/api/organizations";
export type Editor = {
    mode: "unit" | "type" | "move";
    unit?: Unit;
    type?: UnitType;
    parentId?: string;
};

import {useState} from "react";
import {useTranslation} from "react-i18next";
import {id as encode} from "@/api/http";
import {Modal,Select} from "@/components/shared";
import {Button} from "@/components/ui/button";
import {excludedSubtree,flatUnits,localName,useOrganizationWrite} from "./hooks";

export function UnitEditor({editor,types,tree,close}:{editor:Editor;types:UnitType[];tree:Unit[];close:()=>void}) {
  const {t} = useTranslation("organizations");
  const {mode,unit,type} = editor;
  const write = useOrganizationWrite();
  const [draft,set] = useState({
    name:unit?.name ?? type?.name ?? "",arabicName:unit?.arabicName ?? type?.arabicName ?? "",
    code:unit?.code ?? "",description:unit?.description ?? "",typeId:unit?.typeId ?? types[0]?.id ?? "",
    parentId:unit?.parentId ?? editor.parentId ?? "",sortOrder:unit?.sortOrder ?? 0,
  });
  const units = flatUnits(tree);
  const excluded = unit ? excludedSubtree(units,unit.id):new Set<string>();
  const parentOptions = units.filter(row=>row.isActive && !excluded.has(row.id));
  const valid = mode==="move" ? unit && (unit.parentId ?? "")!==draft.parentId :
    draft.name.trim() && (mode==="type" || (draft.typeId && draft.code.trim()));
  const title = mode==="move" ? "move" : unit || type ? "edit" : mode==="type" ? "newType":editor.parentId?"newChild":"newUnit";
  function save() {
    if(!valid || write.isPending)return;
    const names = {name:draft.name.trim(),arabicName:draft.arabicName.trim() || null};
    const parentId = draft.parentId || null;
    if(mode==="type")write.mutate({path:"types",body:{id:type?.id ?? null,...names}},{onSuccess:close});
    else if(mode==="move" && unit)write.mutate({path:"units/"+encode(unit.id)+"/parent",method:"PUT",body:{id:unit.id,parentId}},{onSuccess:close});
    else write.mutate({
      path:unit?"units/"+encode(unit.id):"units",method:unit?"PUT":"POST",
      body:{...names,id:unit?.id,code:draft.code.trim(),typeId:draft.typeId,parentId,description:draft.description.trim() || null,sortOrder:draft.sortOrder},
    },{onSuccess:close});
  }
  return <Modal open locked={write.isPending} title={t(title)} close={close}>
    <form className="stack" onSubmit={event=>{event.preventDefault();save();}}>
      {mode!=="move" && <>
        <label className="field">{t("name")}<input value={draft.name} required dir="auto" onChange={e=>set({...draft,name:e.target.value})}/></label>
        <label className="field">{t("arabicName")}<input value={draft.arabicName} dir="rtl" lang="ar" onChange={e=>set({...draft,arabicName:e.target.value})}/></label>
      </>}
      {mode==="unit" && <>
        <label className="field">{t("code")}<input dir="ltr" value={draft.code} required onChange={e=>set({...draft,code:e.target.value})}/></label>
        <Select required label={t("type")} value={draft.typeId} options={types.map(row=>[row.id,localName(row)])} onChange={typeId=>set({...draft,typeId})}/>
        <label className="field">{t("description")}<textarea dir="auto" value={draft.description} onChange={e=>set({...draft,description:e.target.value})}/></label>
        <label className="field">{t("sort")}<input type="number" value={draft.sortOrder} onChange={e=>set({...draft,sortOrder:Number(e.target.value)})}/></label>
      </>}
      {mode==="move" && <Select label={t("parent")} value={draft.parentId} options={parentOptions.map(row=>[row.id,localName(row)])}
        all={t("root")} onChange={parentId=>set({...draft,parentId})}/>}
      <div className="actions end"><Button variant="outline" onClick={close}>{t("cancel")}</Button>
        <Button type="submit" disabled={!valid || write.isPending}>{t("save")}</Button></div>
    </form>
  </Modal>;
}
