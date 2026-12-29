import { type ChannelMemberDto, type MessageDto } from "@/api/chat";
export type MessageListHandle = {
    jumpToMessage(messageId: string): boolean;
};

import {Fragment,forwardRef,useEffect,useImperativeHandle,useLayoutEffect,useRef,useState} from "react";
import {useTranslation} from "react-i18next";
import {ArrowDown} from "lucide-react";
import {toast} from "sonner";
import {markChannelRead} from "@/api/chat";
import {sessionScope,sessionSignal} from "@/auth/token-store";
import {Empty,Busy} from "@/components/shared";
import {Button} from "@/components/ui/button";
import {describe} from "@/lib/list-helpers";
import {queryClient} from "@/lib/query-client";
import {canMerge,dayKey,dayRuleLabel} from "./chat-utils";
import {Message} from "./message";
import {useConversation} from "./windows";

type Props = {
  channelId:string;
  selfUserId?:string;
  lastReadMessageId?:string|null;
  members?:ChannelMemberDto[];
  onReply?:(parent:MessageDto)=>void;
};
export const MessageList = forwardRef<MessageListHandle,Props>(function MessageList({
  channelId,selfUserId,lastReadMessageId,members,onReply,
},ref){
  const {t} = useTranslation("chat");
  const {query,rows} = useConversation(channelId);
  const latest = rows.at(-1)?.id;
  const own = rows.findLast(row=>row.authorUserId===selfUserId)?.id;
  const log = useRef<HTMLDivElement>(null);
  const anchors = useRef(new Map<string,HTMLDivElement>());
  const timer = useRef<ReturnType<typeof setTimeout>|undefined>(undefined);
  const [flash,light] = useState<string>();
  const [heldAt,hold] = useState<string|null>(null);
  const [initialRead] = useState(lastReadMessageId);
  const [visible,setVisible] = useState(()=>!document.hidden);
  const initial = initialRead ? rows.findIndex(row=>row.id===initialRead):-1;
  const newCount = heldAt===null ? 0 : Math.max(0,rows.length-1-rows.findIndex(row=>row.id===heldAt));
  const wasRead = useRef(lastReadMessageId);
  const older = useRef<{id:string;top:number}|null>(null);

  function jump(id:string) {
    const node = anchors.current.get(id);
    if(!node) return false;
    node.scrollIntoView({block:"center"});
    node.focus({preventScroll:true});light(id);clearTimeout(timer.current);
    timer.current=setTimeout(()=>light(undefined),1800);
    return true;
  }
  useImperativeHandle(ref,()=>({jumpToMessage:jump}),[]);
  useEffect(()=>{
    const visibility = ()=>setVisible(!document.hidden);
    document.addEventListener("visibilitychange",visibility);
    return ()=>{clearTimeout(timer.current);document.removeEventListener("visibilitychange",visibility);};
  },[]);
  useEffect(()=>{
    if(!latest || heldAt!==null || !visible || latest===wasRead.current || latest===lastReadMessageId) return;
    const signal = sessionSignal();
    const scope = sessionScope();
    wasRead.current=latest;
    void markChannelRead(channelId,latest).then(()=>{
      if(signal.aborted) return;
      void queryClient.invalidateQueries({queryKey:[scope,"chat","channels"]});
      void queryClient.invalidateQueries({queryKey:[scope,"chat","channel",channelId]});
    }).catch(()=>{if(wasRead.current===latest)wasRead.current=lastReadMessageId;});
  },[visible,channelId,latest,lastReadMessageId,heldAt]);
  useLayoutEffect(()=>{
    const box = log.current;
    if(!box) return;
    if(older.current && !query.isFetchingNextPage) {
      const point = anchors.current.get(older.current.id);
      if(point) box.scrollTop+=point.getBoundingClientRect().top-older.current.top;
      older.current=null;
    } else if(heldAt===null && !older.current) box.scrollTop=box.scrollHeight;
  },[latest,heldAt,query.isFetchingNextPage,rows]);
  function loadOlder() {
    if(!query.hasNextPage || query.isFetching || older.current || !rows.length) return;
    const id = rows[0].id;
    const point = anchors.current.get(id);
    if(point) older.current={id,top:point.getBoundingClientRect().top};
    void query.fetchNextPage();
  }
  function scroll() {
    const box = log.current;
    if(!box || !latest) return;
    if(box.scrollHeight-box.clientHeight-box.scrollTop<56) hold(null);
    else if(heldAt===null) hold(latest);
    if(box.scrollTop<=38) loadOlder();
  }
  if(query.isPending) return <Busy text={t("list.loading")}/>;
  if(query.isError && !rows.length) return <div role="alert">{describe(query.error)}
    <Button onClick={()=>void query.refetch()}>{t("common:routeError.reload")}</Button></div>;
  if(!rows.length) return <Empty title={t("list.emptyTitle")} body={t("list.emptyBody")}/>;
  return <div className="chat-log-frame">
    <div className="chat-log" ref={log} onScroll={scroll} role="log" aria-label={t("list.logAria")} tabIndex={-1}>
      {query.hasNextPage ?
        <Button size="sm" variant="ghost" disabled={query.isFetching} onClick={loadOlder}>{t("list.loadingOlder")}</Button> :
        <small>{t("list.beginning")}</small>}
      {query.isError && <div role="alert">{describe(query.error)}</div>}
      {rows.map((message,index)=>{
        const previous = rows[index-1];
        const day = !previous || dayKey(message.createdAtUtc)!==dayKey(previous.createdAtUtc);
        const unread = initial>=0 && index===initial+1;
        return <Fragment key={message.id}>
          {day && <div className="chat-rule"><span>{dayRuleLabel(message.createdAtUtc)}</span></div>}
          {unread && <div className="chat-rule unread"><span>{t("list.new")}</span></div>}
          <div tabIndex={-1} ref={node=>{if(node)anchors.current.set(message.id,node);else anchors.current.delete(message.id);}}>
            <Message message={message} selfUserId={selfUserId} isMerged={!day && !unread && canMerge(previous,message)}
              members={members} isLatestOwn={own===message.id} isFlashing={message.id===flash}
              onReply={onReply} onJumpTo={id=>{if(!jump(id))toast(t("page.olderThanWindow"));}}/>
          </div>
        </Fragment>;
      })}
    </div>
    {heldAt!==null && <Button className="chat-latest" size="sm" aria-label={t("list.jumpAria",{count:newCount})}
      onClick={()=>{hold(null);log.current?.focus();}}><ArrowDown/>{newCount>0 && <>{newCount} {t("list.jump",{count:newCount})}</>}</Button>}
  </div>;
});
