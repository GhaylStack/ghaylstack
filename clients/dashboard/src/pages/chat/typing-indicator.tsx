import {useEffect,useState,useRef} from "react";
import {useTranslation} from "react-i18next";
import {useRealtimeEvent} from "@/realtime/realtime-context";
import {useUserDisplay} from "@/lib/use-user-display";
export function TypingIndicator({ channelId, selfUserId, }: {
    channelId: string;
    selfUserId?: string;
}): import("react").JSX.Element {
  const {t} = useTranslation("chat");
  const [writers,setWriters] = useState<string[]>([]);
  const timers = useRef(new Map<string,ReturnType<typeof setTimeout>>());
  useEffect(()=>{
    const active = timers.current;
    return ()=>{active.forEach(timer=>clearTimeout(timer));active.clear();};
  },[channelId]);
  useRealtimeEvent<{channelId:string;userId:string}>("ChatTypingStarted",payload=>{
    const userId = payload?.userId;
    if(!userId || payload.channelId!==channelId || selfUserId===userId) return;
    clearTimeout(timers.current.get(userId));
    setWriters(list=>list.includes(userId)?list:[...list,userId]);
    timers.current.set(userId,setTimeout(()=>{
      setWriters(list=>list.filter(id=>id!==userId));
      timers.current.delete(userId);
    },4000));
  });
  const a = useUserDisplay(writers[0]).name;
  const b = useUserDisplay(writers[1]).name;
  return <small className="chat-typing" role="status" aria-atomic="true">
    {writers.length===1 ? t("typing.one",{name:a}) : writers.length===2 ? t("typing.two",{a,b}) :
      writers.length>2 ? t("typing.many",{a,count:writers.length-1}) : null}
  </small>;
}
