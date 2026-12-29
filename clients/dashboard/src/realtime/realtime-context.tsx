import { type ReactNode } from "react";
export type RealtimeStatus = "idle" | "connecting" | "connected" | "reconnecting" | "error";
type RealtimeContextValue = {
    status: RealtimeStatus;
    on: <T = unknown>(event: string, handler: (payload: T) => void) => () => void;
    invoke: (method: string, ...args: unknown[]) => Promise<void>;
};

import {createContext,useCallback,useContext,useEffect,useEffectEvent,useRef,useState} from "react";
import {useTranslation} from "react-i18next";
import {HubConnectionBuilder,HubConnectionState,LogLevel,type HubConnection} from "@microsoft/signalr";
import {sessionSignal,sessionScope,tokenStore} from "@/auth/token-store";
import {useAuth,useAccess} from "@/auth/use-auth";
import {env} from "@/env";
import {refresh} from "@/hooks/data";
import {aborted} from "@/lib/api-client";

const Context = createContext<RealtimeContextValue|null>(null);
const events = [
  "NotificationCreated", "ChatMessageCreated", "ChatMessageEdited", "ChatMessageDeleted", "ChatMessagePinned",
  "ChatMessageUnpinned", "ChatChannelMemberAdded", "ChatChannelMemberRemoved", "ChatChannelMemberRead",
  "ChatChannelAdded", "ChatChannelRemoved", "ChatChannelRead", "ChatReactionChanged", "ChatTypingStarted", "PresenceChanged",
];
type Listener = (payload:unknown)=>void;
export function RealtimeProvider({children}:{children:ReactNode}) {
  const {user} = useAuth();
  const can = useAccess();
  const {i18n} = useTranslation();
  const language = i18n.language;
  const bell = can("Notifications.Inbox.View");
  const chat = can("Chat.Channels.View");
  const scope = sessionScope();
  const tenant = user?.tenant;
  const [status,setStatus] = useState<RealtimeStatus>("idle");
  const hub = useRef<HubConnection|null>(null);
  const listeners = useRef(new Map<string,Set<Listener>>());
  const on = useCallback(<T,>(name:string,handle:(data:T)=>void) => {
    const subscribers = listeners.current.get(name) ?? new Set<Listener>();
    subscribers.add(handle as Listener);
    listeners.current.set(name,subscribers);
    return () => {subscribers.delete(handle as Listener);};
  },[]);
  const invoke = useCallback(async (method:string,...args:unknown[])=>{
    const connection = hub.current;
    if(scope!==sessionScope() || connection?.state!==HubConnectionState.Connected) return;
    await connection.invoke(method,...args);
  },[scope]);
  useEffect(()=>{
    if (!scope || !tenant || (!chat && !bell)) return;
    const signal = sessionSignal();
    let stopped = false;
    const active = () => !stopped && !signal.aborted && scope===sessionScope();
    const connection = new HubConnectionBuilder().withUrl(env.apiBase+"/api/v1/realtime/hub",{
      headers:{tenant,"Accept-Language":language},withCredentials:false,
      accessTokenFactory:()=>{if(!active()) throw aborted();return tokenStore.getAccessToken() || "";},
    }).configureLogging(LogLevel.None).withAutomaticReconnect([2000,5000,10000,30000]).build();
    hub.current=connection;
    let restart:ReturnType<typeof setTimeout>|undefined;
    let notify:ReturnType<typeof setTimeout>|undefined;
    let changes:ReturnType<typeof setTimeout>|undefined;
    function later() {
      if (!active()) return;
      setStatus("error");
      clearTimeout(restart);
      restart = setTimeout(()=>void start(),5000);
    }
    async function start() {
      if (!active() || connection.state!==HubConnectionState.Disconnected) return;
      setStatus("connecting");
      try { await connection.start(); if (active()) setStatus("connected"); } catch { later(); }
    }
    connection.onreconnecting(()=>{if(active()) setStatus("reconnecting");});
    connection.onreconnected(()=>{
      if (!active()) return;
      setStatus("connected");
      if(chat) void refresh("chat");
      if(bell) void refresh("notifications");
    });
    connection.onclose(later);
    for(const name of events) {
      if (name==="NotificationCreated" ? !bell : !chat) continue;
      connection.on(name,(payload:unknown)=>{
        if(!active()) return;
        if(name==="NotificationCreated") {
          clearTimeout(notify);
          notify=setTimeout(()=>{if(active()) void refresh("notifications");},120);
        }
        if (name.startsWith("Chat") && name!=="ChatTypingStarted" && name!=="ChatMessageCreated" && !changes) {
          changes=setTimeout(()=>{
            changes=undefined;
            if(active()) void refresh("chat");
          },150);
        }
        listeners.current.get(name)?.forEach(fn=>fn(payload));
      });
    }
    function stop() {
      stopped=true;
      clearTimeout(restart);clearTimeout(notify);clearTimeout(changes);
      for(const name of events) connection.off(name);
      if (hub.current===connection) hub.current=null;
      void connection.stop().catch(()=>{});
    }
    signal.addEventListener("abort",stop,{once:true});
    void start();
    return ()=>{ signal.removeEventListener("abort",stop);if (!stopped) stop(); };
  },[scope,tenant,bell,chat,language]);
  return <Context.Provider value={{status,on,invoke}}>{children}</Context.Provider>;
}
export function useRealtime() {
  const value = useContext(Context);
  if (!value) throw new Error("Missing RealtimeProvider");
  return value;
}
export function useRealtimeEvent<T=unknown>(event:string,handler:(payload:T)=>void,_deps?:ReadonlyArray<unknown>) {
  // useEffectEvent always sees the latest closure. The optional list is accepted for callers sharing hook signatures.
  void _deps;
  const {on} = useRealtime();
  const deliver = useEffectEvent(handler);
  useEffect(()=>on<T>(event,payload=>deliver(payload)),[event,on]);
}
