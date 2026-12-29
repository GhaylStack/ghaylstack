import { type ChannelMemberDto, type MessageDto } from "@/api/chat";

import {useState} from "react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {CheckCheck,MessageSquare,Pencil,Pin,PinOff,Reply,SmilePlus,Trash2} from "lucide-react";
import {addReaction,deleteMessage,editMessage,pinMessage,removeReaction,unpinMessage} from "@/api/chat";
import {useAccess} from "@/auth/use-auth";
import {useAction} from "@/hooks/data";
import {useUserDisplay} from "@/lib/use-user-display";
import {formatNumber} from "@/lib/list-helpers";
import {Avatar} from "@/components/ui/avatar";
import {Button} from "@/components/ui/button";
import {Confirm,Result} from "@/components/shared";
import {groupReactions,shortDateTime,shortTime} from "./chat-utils";
import {Body,Attachment} from "./message-content";
import {useConversation} from "./windows";

function Thread({parent,self}:{parent:MessageDto;self?:string}) {
  const {t} = useTranslation("chat");
  const {query,rows} = useConversation(parent.channelId,parent.id);
  return <div className="chat-thread">
    <Result query={query}>{()=> <>
      {query.hasNextPage && <Button variant="ghost" size="sm" disabled={query.isFetchingNextPage}
        onClick={()=>void query.fetchNextPage()}>{t("list.loadingOlder")}</Button>}
      {rows.filter(row=>row.parentMessageId===parent.id).map(row=>
        <Message key={row.id} message={row} isMerged={false} selfUserId={self}/>)}
    </>}</Result>
  </div>;
}
export function Message({ message, selfUserId, isMerged, onReply, onJumpTo, isFlashing, members, isLatestOwn, }: {
    message: MessageDto;
    selfUserId?: string;
    isMerged: boolean;
    onReply?: (parent: MessageDto) => void;
    onJumpTo?: (messageId: string) => void;
    isFlashing?: boolean;
    members?: ChannelMemberDto[];
    isLatestOwn?: boolean;
}): import("react").JSX.Element {
  const {t} = useTranslation("chat");
  const can = useAccess();
  const action = useAction("chat");
  const author = useUserDisplay(message.authorUserId);
  const [mode,set] = useState<"edit"|"delete"|"react"|"replies">();
  const [body,change] = useState("");
  const mine = !!selfUserId && message.authorUserId===selfUserId;
  const live = !message.deletedAtUtc;
  const respond = live && can("Chat.Messages.Send");
  const modify = live && mine && can("Chat.Messages.EditOwn");
  const remove = live && mine && can("Chat.Messages.DeleteOwn");
  const close = ()=>set(undefined);
  const others = (members??[]).filter(member=>member.userId!==selfUserId);
  const read = others.filter(member=>member.lastReadMessageId===message.id).length;
  const reactions = groupReactions(message,selfUserId);
  function react(emoji:string) {
    if(!respond) return;
    const own = reactions.some(row=>row.emoji===emoji && row.mine);
    void action.run(()=>own?removeReaction(message.id,emoji):addReaction(message.id,emoji),close);
  }
  function save() {
    if(modify && body.trim()) void action.run(()=>editMessage(message.id,body.trim()),close);
  }
  return <article className={"chat-message"+(isFlashing?" flash":"")+(isMerged?" merged":"")}>
    <span className="chat-by">{!isMerged && <Avatar name={author.name} src={author.imageUrl}/>}</span>
    <div className="chat-bubble">
      <header className="row">
        <strong className={isMerged?"sr-only":""}><bdi>{author.name}</bdi>{mine && <small> · {t("message.you")}</small>}</strong>
        <time dateTime={message.createdAtUtc} title={shortDateTime(message.createdAtUtc)}>{shortTime(message.createdAtUtc)}</time>
        {live && message.editedAtUtc && <small>{t("message.edited")}</small>}
        {live && message.isPinned && <small className="row"><Pin/>{t("message.pinned")}</small>}
      </header>
      {!live ? <p>{t("message.deleted")}</p> : modify && mode==="edit" ? <form className="stack" onSubmit={e=>{e.preventDefault();save();}}>
        <textarea dir="auto" value={body} onChange={e=>change(e.target.value)} aria-label={t("message.editAria")}
          onKeyDown={e=>{
            if(e.nativeEvent.isComposing) return;
            if(e.key==="Escape") close();
            if(e.key==="Enter" && !e.shiftKey) {e.preventDefault();save();}
          }}/>
        <small>{t("message.editHint")}</small>
        <div className="actions">
          <Button size="sm" variant="ghost" disabled={action.pending} onClick={close}>{t("message.editCancel")}</Button>
          <Button type="submit" size="sm" disabled={action.pending || !body.trim()}>{t("message.editSave")}</Button>
        </div>
      </form> : <>
        {message.parentMessageId && onJumpTo && <button className="chat-parent" onClick={()=>onJumpTo(message.parentMessageId!)}>
          <Reply/>{t("message.replyingTo")} {t("message.aMessage")}
        </button>}
        <Body text={message.body}/>
        {message.attachments?.map(asset=><Attachment key={asset.id} asset={asset}/>)}
        <div className="row chat-tags">
          {reactions.map(({emoji,mine:own,count})=><button key={emoji} type="button" aria-pressed={own}
            disabled={!respond || action.pending} onClick={()=>react(emoji)}
            aria-label={t(own?"message.reactionRemoveAria":"message.reactionAddAria",{emoji,n:count})}>{emoji} {count}</button>)}
          {!message.parentMessageId && message.replyCount>0 && <Button variant="link" size="xs"
            aria-expanded={mode==="replies"} onClick={()=>set(mode==="replies"?undefined:"replies")}>
            <MessageSquare/>{formatNumber(message.replyCount)} {t("message.reply")}
          </Button>}
        </div>
        {isLatestOwn && mine && read>0 && <small className="row"><CheckCheck/>
          {t(others.length===1?"message.seen":read===others.length?"message.seenEveryone":"message.seenByN",{n:read})}
        </small>}
        <div className="chat-tools">
          {respond && onReply && <Button variant="ghost" size="icon-sm" aria-label={t("message.reply")} title={t("message.reply")}
            onClick={()=>onReply(message)}><Reply/></Button>}
          {respond && <><Button variant="ghost" size="icon-sm" aria-expanded={mode==="react"}
            aria-label={t("message.react")} title={t("message.react")} onClick={()=>set(mode==="react"?undefined:"react")}><SmilePlus/></Button>
            <Button variant="ghost" size="icon-sm" disabled={action.pending}
              aria-label={t(message.isPinned?"message.unpin":"message.pin")} title={t(message.isPinned?"message.unpin":"message.pin")}
              onClick={()=>void action.run(()=>message.isPinned?unpinMessage(message.id):pinMessage(message.id),
                ()=>toast.success(t(message.isPinned?"message.unpinned":"message.pinnedToast")))}>
              {message.isPinned?<PinOff/>:<Pin/>}
            </Button></>}
          {modify && <Button variant="ghost" size="icon-sm" aria-label={t("message.edit")} title={t("message.edit")}
            onClick={()=>{change(message.body||"");set("edit");}}><Pencil/></Button>}
          {remove && <Button variant="ghost" size="icon-sm" aria-label={t("message.delete")} title={t("message.delete")}
            onClick={()=>set("delete")}><Trash2/></Button>}
        </div>
        {respond && mode==="react" && <div className="row chat-emojis">
          {["👍","❤️","🎉","👏","😂","😊","👀","🙏"].map(emoji=><button key={emoji} onKeyDown={e=>{if(e.key==="Escape")close();}} aria-label={t("message.reactAria",{emoji})}
            disabled={action.pending} onClick={()=>react(emoji)}>{emoji}</button>)}
        </div>}
        {remove && mode==="delete" && <Confirm title={t("message.deleteTitle")} label={t("message.deleteConfirm")}
          close={close} pending={action.pending} act={()=>void action.run(()=>deleteMessage(message.id),()=>{
            toast.success(t("message.toastDeleted"));close();
          })}>
          <p>{t("message.deleteDescription")}</p><blockquote dir="auto">{message.body || t("message.deleteNoPreview")}</blockquote>
        </Confirm>}
        {mode==="replies" && <Thread parent={message} self={selfUserId}/>}
      </>}
    </div>
  </article>;
}
