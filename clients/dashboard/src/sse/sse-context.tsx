import { type ReactNode } from "react";
export type SseStatus = "idle" | "connecting" | "connected" | "reconnecting" | "error";
export type SseEvent = {
    id: string;
    type: string;
    data: unknown;
    rawData: string;
    receivedAt: number;
};
type SseStatusValue = {
    status: SseStatus;
    eventCount: number;
};
type SseEventsValue = {
    events: SseEvent[];
};

import {createContext,useContext,useEffect,useState} from "react";
import {useAuth} from "@/auth/use-auth";
import {sessionScope,sessionSignal} from "@/auth/token-store";
import {env} from "@/env";
import {activeLanguage} from "@/i18n";
import {eventDecoder} from "./decode";
import {issueSseToken} from "./sse-api";

const State = createContext<SseStatusValue>({status:"idle",eventCount:0});
const Items = createContext<SseEventsValue>({events:[]});
export function SseProvider({children}:{children:ReactNode}) {
  const {user} = useAuth();
  const scope = sessionScope();
  const tenant = user?.tenant;
  const [status,setStatus] = useState<SseStatus>("idle");
  const [events,setEvents] = useState<SseEvent[]>([]);
  useEffect(()=>{
    if (!tenant || !scope) return;
    const controller = new AbortController();
    const signal = AbortSignal.any([controller.signal,sessionSignal()]);
    const active = () => scope === sessionScope() && !signal.aborted;
    let timer:ReturnType<typeof setTimeout>|undefined;
    let delay = 1000;
    async function connect() {
      if (!active()) return;
      setStatus(delay===1000 ? "connecting":"reconnecting");
      try {
        const {token} = await issueSseToken();
        if (!active() || !token) throw new Error("SSE token unavailable");
        const response = await fetch(env.apiBase+"/api/v1/sse/stream?token="+encodeURIComponent(token),{
          signal,credentials:"omit",redirect:"error",cache:"no-store",
          headers:{Accept:"text/event-stream","Accept-Language":activeLanguage(),tenant:tenant!},
        });
        if (!response.ok || !response.body) throw new Error(String(response.status));
        const reader = response.body.getReader();
        if(active()) setStatus("connected");
        const decode = eventDecoder(event=>{
          if (!active()) return;
          delay=1000;
          setEvents(previous=>[event,...previous.slice(0,199)]);
        });
        try {
          while (active()) {
            const {value,done} = await reader.read();
            decode(value);
            if(done) break;
          }
        } finally { reader.releaseLock(); }
        if (active()) setStatus("reconnecting");
      } catch { if (active()) setStatus("error"); }
      if (active()) {
        timer=setTimeout(()=>void connect(),delay);
        delay=Math.min(30000,delay*2);
      }
    }
    void connect();
    return ()=>{controller.abort();clearTimeout(timer);};
  },[scope,tenant]);
  return <State.Provider value={{status,eventCount:events.length}}><Items.Provider value={{events}}>{children}</Items.Provider></State.Provider>;
}
export const useSseStatus = () => useContext(State);
export const useSseEvents = () => useContext(Items);
export const useSse = () => ({...useSseStatus(),...useSseEvents()});
