import {useMutation} from "@tanstack/react-query";
import {toast} from "sonner";
import {readOrganization,writeOrganization,type Unit,type UnitType} from "@/api/organizations";
import {useAccess} from "@/auth/use-auth";
import {useData,refresh} from "@/hooks/data";
import {isArabic} from "@/lib/regional";
import {describe} from "@/lib/list-helpers";
import {isAbort} from "@/lib/api-client";
import i18n from "@/i18n";
export function useOrganizations<T>(path:string,enabled=true) {
  const can = useAccess();
  return useData(["organizations",path],()=>readOrganization<T>(path),enabled && can("Organizations.View"));
}
export function useOrganizationWrite() {
  return useMutation({
    mutationFn:writeOrganization,
    onSuccess:async()=>{await refresh("organizations");toast.success(i18n.t("organizations:saved"));},
    onError:error=>{if(!isAbort(error))toast.error(describe(error));},
  });
}
export const localName = (row?:UnitType)=>row && (isArabic() && row.arabicName?.trim() || row.name || row.arabicName) || "—";
export function flatUnits(rows:Unit[]) {
  const units = new Map<string,Unit>();
  const visit=(row:Unit & {children?:Unit[]})=>{
    if(units.has(row.id))return;
    units.set(row.id,row);row.children?.forEach(visit);
  };
  rows.forEach(visit);
  return Array.from(units.values());
}
export function excludedSubtree(rows:Unit[],root:string) {
  const result = new Set<string>([root]);
  for(const id of result) for(const unit of rows) if(unit.parentId===id) result.add(unit.id);
  return result;
}
