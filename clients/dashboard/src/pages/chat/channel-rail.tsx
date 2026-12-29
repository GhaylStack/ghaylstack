import {useState} from "react";
import {useSearchParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {Hash,Lock,Plus,SquarePen} from "lucide-react";
import {type ChannelDto,createChannel,findOrCreateDm,listMyChannels} from "@/api/chat";
import {useAction,useData} from "@/hooks/data";
import {useAccess} from "@/auth/use-auth";
import {RealtimeStatusPill} from "@/components/realtime/realtime-status-pill";
import {Avatar} from "@/components/ui/avatar";
import {Button} from "@/components/ui/button";
import {Modal,Pager,Result} from "@/components/shared";
import {channelTitle} from "./chat-utils";
import {PersonSearch,useChannelName} from "./people";

function Entry({channel,self,selected,select}:{channel:ChannelDto;self?:string;selected:boolean;select:(id:string)=>void}) {
  const {t} = useTranslation("chat");
  const {name,peer,online,imageUrl} = useChannelName(channel,self);
  const Icon = channel.isPrivate ? Lock : Hash;
  return <button className="channel-entry" type="button" aria-current={selected?"page":undefined} onClick={()=>select(channel.id)}>
    {peer ? <Avatar size="sm" name={name} src={imageUrl} status={online?"online":"offline"}/> : <Icon/>}
    <bdi>{name}</bdi>
    {channel.unreadCount>0 && <span className="badge tone-brand" aria-label={t("rail.unreadAria",{n:channel.unreadCount})}>{channel.unreadCount}</span>}
  </button>;
}
export function ChannelRail({ selectedChannelId, onSelect, selfUserId, hasActiveChannel, }: {
    selectedChannelId?: string;
    onSelect: (channelId: string) => void;
    selfUserId?: string;
    hasActiveChannel?: boolean;
}): import("react").JSX.Element {
  const can = useAccess();
  const {t} = useTranslation("chat");
  const [page,move] = useState(1);
  const [term,type] = useState("");
  const [choice,change] = useState<"channel"|"dm">();
  const [params,update] = useSearchParams();
  const dialog = params.has("create") ? "channel":choice;
  function close() {
    change(undefined);
    if (params.has("create")) {
      const rest = new URLSearchParams(params);
      rest.delete("create");
      update(rest,{replace:true});
    }
  }
  const read = useData(["chat","channels",page],()=>listMyChannels({page,pageSize:100}),can("Chat.Channels.View"));
  const action = useAction("chat");
  const create = can("Chat.Channels.Create");
  const dm = create && can("Users.View");
  function select(id:string) {change(undefined);onSelect(id);}
  return <aside className={"channel-rail"+(hasActiveChannel?" selected":"")} aria-label={t("rail.brand")}>
    <div className="section-heading"><h1>{t("rail.brand")} <RealtimeStatusPill announce/></h1><div className="row">
      {create && <button className="icon" aria-label={t("rail.newChannel")} title={t("rail.newChannel")} onClick={()=>change("channel")}><Plus/></button>}
      {dm && <button className="icon" aria-label={t("rail.newDm")} title={t("rail.newDm")} onClick={()=>change("dm")}><SquarePen/></button>}
    </div></div>
    <input type="search" value={term} placeholder={t("rail.filterPlaceholder")} aria-label={t("rail.filterPlaceholder")} onChange={e=>type(e.target.value)}/>
    <Result query={read}>{channels=>{
      const visible = channels.filter(channel=>[channelTitle(channel,selfUserId),channel.slug,channel.description,
        ...channel.members.map(member=>member.userId)].some(text=>text?.toLocaleLowerCase().includes(term.trim().toLocaleLowerCase())));
      return <>
        <nav className="chat-groups">{[true,false].map(named=>{
          const group = visible.filter(item=>(item.type==="Channel")===named);
          return <section key={String(named)}><h2>{t(named ? "rail.sectionChannels":"rail.sectionDms")}</h2>
            {group.length ? group.map(channel=><Entry key={channel.id} channel={channel} self={selfUserId}
              selected={selectedChannelId===channel.id} select={onSelect}/>) :
              <small>{t(term ? "rail.noMatches" : named ? "rail.noChannels":"rail.noConversations")}</small>}
          </section>;
        })}</nav>
        <small>{term ? t("rail.footerFiltered",{shown:visible.length,total:channels.length}) : t("rail.footerCount",{count:channels.length})}</small>
        {(page>1 || channels.length===100) && <Pager page={page} change={move} size={100}
          total={(page-1)*100+channels.length+Number(channels.length===100)}/>}
      </>;
    }}</Result>
    {dialog==="channel" && create && <Modal open title={t("rail.createTitle")} description={t("rail.createDescription")}
      close={close} locked={action.pending}>
      <form className="stack" onSubmit={e=>{
        e.preventDefault();
        const data = new FormData(e.currentTarget);
        const name = String(data.get("name")||"").trim();
        if(name) void action.run(()=>createChannel({name,description:String(data.get("description")||"").trim()||null,
          isPrivate:data.has("private")}),select);
      }}>
        <label className="field">{t("rail.nameLabel")}<input required name="name" pattern=".*\S.*" placeholder={t("rail.namePlaceholder")}/></label>
        <label className="field">{t("rail.descLabel")}<textarea name="description" placeholder={t("rail.descPlaceholder")}/></label>
        <label className="row"><input type="checkbox" name="private"/>{t("rail.privateLabel")}</label>
        <small>{t("rail.privateHint")}</small>
        <div className="actions"><Button variant="outline" disabled={action.pending} onClick={close}>{t("rail.cancel")}</Button>
          <Button type="submit" disabled={action.pending}>{t("rail.createSubmit")}</Button></div>
      </form>
    </Modal>}
    {dialog==="dm" && dm && <Modal open title={t("rail.dmTitle")} description={t("rail.dmDescription")} close={close} locked={action.pending}>
      <PersonSearch exclude={selfUserId?[selfUserId]:[]} disabled={action.pending} pick={userId=>void action.run(()=>findOrCreateDm([userId]),select)}/>
    </Modal>}
  </aside>;
}
