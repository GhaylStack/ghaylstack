import {useAccess} from "@/auth/use-auth";
import {getPresence,type PresenceEntry} from "@/api/chat";
import {sessionScope} from "@/auth/token-store";
import {useData} from "@/hooks/data";
import {queryClient} from "@/lib/query-client";
import {useRealtimeEvent} from "./realtime-context";
export function usePresence(userId:string|null|undefined) {
  const can = useAccess();
  const key = ["presence",userId];
  const presence = useData(key,()=>getPresence(userId ? [userId]:[]),!!userId && can("Chat.Channels.View"));
  useRealtimeEvent<PresenceEntry>("PresenceChanged",entry=>{
    if (entry?.userId===userId) queryClient.setQueryData([sessionScope(),...key],[entry]);
  });
  return presence.data?.some(entry=>entry.userId===userId && entry.online) ?? false;
}
