import "./chat.css";

import {useEffect,useState,useRef} from "react";
import {useNavigate,useParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {ArrowLeft,Hash,Lock,Search,Settings2} from "lucide-react";
import {toast} from "sonner";
import {getChannelById,listMyChannels,type ChannelDto,type MessageDto} from "@/api/chat";
import {id} from "@/api/http";
import {useAuth,useAccess} from "@/auth/use-auth";
import {useData} from "@/hooks/data";
import {useRealtime} from "@/realtime/realtime-context";
import {Avatar} from "@/components/ui/avatar";
import {Button} from "@/components/ui/button";
import {Busy,Denied,Empty} from "@/components/shared";
import {ChannelRail} from "./channel-rail";
import {ChannelSettingsDialog} from "./channel-settings";
import {MessageList,type MessageListHandle} from "./message-list";
import {TypingIndicator} from "./typing-indicator";
import {Composer} from "./composer";
import {ChatSearchOverlay} from "./chat-search";
import {ChatPinnedBar} from "./chat-pinned";
import {useChannelName} from "./people";

function Room({channel,self,back}:{channel:ChannelDto;self?:string;back:()=>void}) {
  const {t} = useTranslation("chat");
  const {name,peer,imageUrl,online} = useChannelName(channel,self);
  const {invoke,status} = useRealtime();
  const [reply,setReply] = useState<MessageDto>();
  const [dialog,select] = useState<"search"|"settings">();
  const list = useRef<MessageListHandle>(null);
  const membership = channel.members.find(member=>member.userId===self);
  const Icon = channel.isPrivate ? Lock : Hash;
  useEffect(()=>{
    if(status==="connected") void invoke("JoinChannel",channel.id).catch(()=>{});
  },[invoke,status,channel.id]);
  function jump(messageId:string) {
    requestAnimationFrame(()=>{
      if(list.current && !list.current.jumpToMessage(messageId))toast(t("page.olderThanWindow"));
    });
  }
  return <>
    <header className="chat-head">
      <button className="icon chat-back" aria-label={t("page.backToChannels")} onClick={back}><ArrowLeft/></button>
      {peer ? <Avatar name={name} src={imageUrl} status={online?"online":"offline"}/> : <Icon/>}
      <div className="chat-heading"><h2><bdi>{name}</bdi></h2>
        <small>{t("page.member",{count:channel.members.length})}{channel.description && <> · <bdi>{channel.description}</bdi></>}</small>
      </div>
      <button className="icon" title={t("page.searchMessages")} aria-label={t("page.searchMessages")} onClick={()=>select("search")}><Search/></button>
      <button className="icon" title={t("page.channelSettings")} aria-label={t("page.channelSettings")} onClick={()=>select("settings")}><Settings2/></button>
    </header>
    <ChatPinnedBar channelId={channel.id} onJump={jump}/>
    <MessageList ref={list} channelId={channel.id} selfUserId={self} members={channel.members}
      lastReadMessageId={membership?.lastReadMessageId} onReply={setReply}/>
    <TypingIndicator channelId={channel.id} selfUserId={self}/>
    <Composer channelId={channel.id} channelTitle={name} channelType={channel.type}
      selfUserId={self} replyTo={reply} onClearReply={()=>setReply(undefined)}/>
    {dialog==="search" && <ChatSearchOverlay channelId={channel.id} onJump={jump} onClose={()=>select(undefined)}/>}
    {dialog==="settings" && <ChannelSettingsDialog open onOpenChange={open=>{if(!open)select(undefined);}} channel={channel} selfUserId={self}/>}
  </>;
}
export function ChatPage(): import("react").JSX.Element {
  const {t} = useTranslation("chat");
  const {user} = useAuth();
  const can = useAccess();
  const navigate = useNavigate();
  const {channelId} = useParams();
  const [rail,showRail] = useState(false);
  const allowed = can("Chat.Channels.View");
  const channels = useData(["chat","channels",1],()=>listMyChannels(),allowed);
  const selected = channelId || channels.data?.[0]?.id;
  const active = useData(["chat","channel",selected],()=>getChannelById(selected!),allowed && !!selected);
  const back = ()=>showRail(true);
  if(!allowed) return <Denied/>;
  return <div className={"chat-board panel"+(rail || !selected?" rail-only":"")}>
    <ChannelRail selfUserId={user?.id} selectedChannelId={selected} hasActiveChannel={!rail && !!selected}
      onSelect={next=>{showRail(false);void navigate("/chat/"+id(next));}}/>
    <div className="chat-room">
      {!selected ? channels.isLoading ? <Busy text={t("rail.loading")}/> :
        <Empty title={t("page.emptyTitle")} body={t("page.emptyBody")}/> :
        active.isPending ? <Busy text={t("page.loadingChannel")}/> :
        active.isError || active.data.id!==selected ?
        <Empty title={t("page.channelUnreachable")} action={<div className="actions">
          <Button variant="outline" onClick={()=>{back();void navigate("/chat");}}>{t("page.backToChannels")}</Button>
          <Button onClick={()=>void active.refetch()}>{t("common:routeError.reload")}</Button>
        </div>}/> :
        <Room key={selected} channel={active.data} self={user?.id} back={back}/>}
    </div>
  </div>;
}
