import {useMutation} from "@tanstack/react-query";
import {toast} from "sonner";
import {readWorkflow,writeWorkflow} from "@/api/workflows";
import {useData,refresh} from "@/hooks/data";
import {isAbort} from "@/lib/api-client";
import {describe} from "@/lib/list-helpers";
export function useWorkflow<T>(path:string) {
  return useData(["workflows",path],()=>readWorkflow<T>(path));
}
export function useWorkflowWrite(){
  return useMutation({mutationFn:writeWorkflow,onSuccess:()=>refresh("workflows"),
    onError:error=>{if(!isAbort(error))toast.error(describe(error));}});
}
