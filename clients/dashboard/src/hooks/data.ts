import {useEffect,useRef,useState} from "react";
import {useQuery} from "@tanstack/react-query";
import {toast} from "sonner";
import {useAuth} from "@/auth/use-auth";
import {sessionScope,sessionSignal} from "@/auth/token-store";
import {isAbort} from "@/lib/api-client";
import {queryClient} from "@/lib/query-client";
import {describe} from "@/lib/list-helpers";

export function useData<T>(key:readonly unknown[],fetcher:(signal:AbortSignal)=>Promise<T>,enabled=true,interval?:number,staleTime=30000) {
  const {isAuthenticated,permissionsHydrated} = useAuth();
  const scope = sessionScope();
  return useQuery({
    queryKey:[scope,...key],
    queryFn:({signal}) => {
      if (scope !== sessionScope()) throw new DOMException("Session changed","AbortError");
      return fetcher(signal);
    },
    enabled:enabled && isAuthenticated && permissionsHydrated,
    refetchInterval:interval || false,staleTime,
  });
}

export async function refresh(...keys:string[]) {
  const scope = sessionScope();
  await Promise.all(keys.map(key => queryClient.invalidateQueries({queryKey:[scope,key]})));
}

export function useAction(...keys:string[]) {
  const [pending,setPending] = useState(false);
  const [error,setError] = useState<unknown>();
  const lock = useRef(false);
  const live = useRef(true);
  useEffect(() => {live.current = true;return () => {live.current = false;};},[]);
  async function run<T>(fn:()=>Promise<T>,success?:(result:T)=>void,fail?:(error:unknown)=>void) {
    if (lock.current || !live.current) return;
    lock.current = true;
    setPending(true);
    setError(undefined);
    const signal = sessionSignal();
    try {
      const result = await fn();
      signal.throwIfAborted();
      await refresh(...keys);
      if (!signal.aborted && live.current) success?.(result);
    } catch (reason) {
      if (!signal.aborted && live.current && !isAbort(reason)) {
        setError(reason);
        if (fail) fail(reason); else toast.error(describe(reason));
      }
    } finally {
      lock.current = false;
      if (live.current) setPending(false);
    }
  }
  return {run,pending,error,clear:()=>setError(undefined)};
}

export function useDebounced<T>(value:T,delay=300) {
  const [applied,setApplied] = useState(value);
  useEffect(() => {
    const id = setTimeout(() => setApplied(value),delay);
    return () => clearTimeout(id);
  },[value,delay]);
  return applied;
}

export function useFilters<T extends object>(initial:T) {
  const [filters,set] = useState(initial);
  const [page,setPage] = useState(1);
  function change(patch:Partial<T>) { set(old => ({...old,...patch})); setPage(1); }
  return {filters,change,page,setPage,reset:() => {set(initial);setPage(1);}};
}
