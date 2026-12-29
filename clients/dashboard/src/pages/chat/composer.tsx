import { type ChannelTypeValue, type MessageDto } from "@/api/chat";

import {useEffect,useRef,useState} from "react";
import {useTranslation} from "react-i18next";
import {Paperclip,Send,X} from "lucide-react";
import {toast} from "sonner";
import {sendMessage} from "@/api/chat";
import {searchUsers,type UserDto} from "@/api/identity";
import {useAccess} from "@/auth/use-auth";
import {sessionSignal} from "@/auth/token-store";
import {useAction,useData,useDebounced} from "@/hooks/data";
import {useFileUpload} from "@/hooks/use-file-upload";
import {authorizedUrl} from "@/lib/file-links";
import {useUserDisplay} from "@/lib/use-user-display";
import {useRealtime} from "@/realtime/realtime-context";
import {Button} from "@/components/ui/button";
import {mentionAt} from "./chat-utils";
import {MentionPicker} from "./mention-picker";
export function Composer({ channelId, channelTitle, channelType, selfUserId, replyTo, onClearReply, }: {
    channelId: string;
    channelTitle: string;
    channelType?: ChannelTypeValue;
    selfUserId?: string;
    replyTo?: MessageDto | null;
    onClearReply?: () => void;
}): import("react").JSX.Element {
  const {t} = useTranslation("chat");
  const can = useAccess();
  const {invoke} = useRealtime();
  const [body,change] = useState("");
  const [mention,lookup] = useState<ReturnType<typeof mentionAt>>(null);
  const [highlight,move] = useState(0);
  const draft = useRef<HTMLTextAreaElement>(null);
  const fileInput = useRef<HTMLInputElement>(null);
  const attempt = useRef<string|null>(null);
  const lastNotification = useRef(0);
  const term = useDebounced(mention?.term ?? "",220);
  const users = useData(["users","mentions",term],()=>searchUsers({search:term,isActive:true}),
    can("Users.View") && !!term && !!mention);
  const candidates = term===mention?.term ? users.data?.items.filter(user=>
    user.isActive && user.userName && user.id && user.id!==selfUserId).slice(0,8) ?? [] : [];
  const searching = term!==mention?.term || users.isLoading;
  const offering = can("Users.View") && !!mention && (searching || candidates.length>0);
  const action = useAction("chat");
  const upload = useFileUpload({ownerId:channelId,ownerType:"ChatChannel",category:file=>
    file.type.startsWith("image/")?"Image":"Document",visibility:"Private",maxBytes:50*1024**2});
  const {progress,isUploading} = upload;
  const asset = progress?.fileAsset;
  const allowed = can("Chat.Messages.Send");
  const files = allowed && can("Files.Upload");
  const ready = allowed && !action.pending && !isUploading && (!!body.trim() || !!asset);
  const replyId = replyTo?.channelId===channelId ? replyTo.id : null;
  const replying = useUserDisplay(replyId?replyTo?.authorUserId:null);
  useEffect(()=>{attempt.current=null;if(replyId) draft.current?.focus();},[replyId]);
  function resetAttempt() {attempt.current=null;action.clear();}
  function attach(file?:File) {
    if(!file || !files || action.pending) return;
    if(asset || isUploading) {toast.error(t("composer.replaceAttachment"));return;}
    resetAttempt();
    void upload.upload(file).catch(()=>{ /* Progress presents a localized failure. */ });
  }
  function update(text:string,caret:number) {
    change(text);resetAttempt();move(0);lookup(mentionAt(text,caret));
    if(Date.now()-lastNotification.current>=3000 && text.trim()) {
      lastNotification.current=Date.now();void invoke("Typing",channelId).catch(()=>{});
    }
  }
  function select(user:UserDto) {
    if(!mention || !user.userName || action.pending) return;
    const start = body.slice(0,mention.start)+"@"+user.userName+" ";
    update(start+body.slice(mention.end),start.length);
    requestAnimationFrame(()=>{
      draft.current?.focus();draft.current?.setSelectionRange(start.length,start.length);
    });
  }
  function send() {
    if(!ready) return;
    lookup(null);
    const idempotencyKey = attempt.current ??= crypto.randomUUID();
    const signal = sessionSignal();
    void action.run(async ()=>{
      const attachments = asset ? [{
        fileAssetId:asset.id,url:await authorizedUrl(asset.id,true),contentType:asset.contentType,
        fileName:asset.originalFileName,sizeBytes:asset.sizeBytes,
      }] : [];
      signal.throwIfAborted();
      return sendMessage({channelId,body:body.trim(),parentMessageId:replyId,attachments,idempotencyKey});
    },()=>{
      attempt.current=null;change("");upload.reset();onClearReply?.();
      requestAnimationFrame(()=>draft.current?.focus());
    },()=>toast.error(t("composer.sendFailed")));
  }
  if(!allowed) return <></>;
  const channel = channelType==="Channel";
  return <form className="composer" onSubmit={e=>{e.preventDefault();send();}}
    onDragOver={e=>{if(files)e.preventDefault();}}
    onDrop={e=>{e.preventDefault();attach(e.dataTransfer.files[0]);}}>
    {replyId && <div className="chat-quotation">
      <span><strong>{t("composer.replyingTo")} <bdi>{replying.name}</bdi></strong>
        <bdi>{replyTo?.body || t("composer.noTextEmpty")}</bdi></span>
      <Button variant="ghost" size="icon-sm" disabled={action.pending}
        aria-label={t("composer.clearReplyAria")} onClick={onClearReply}><X/></Button>
    </div>}
    {progress && <div className="chat-quotation">
      <span><bdi>{progress.fileName}</bdi>
        {isUploading && <progress value={progress.percent} max={100} aria-label={t("composer.uploadProgressAria")}/>}
        <small role={progress.status==="error"?"alert":"status"}>{progress.error ??
          t(({done:"composer.readyToSend",preparing:"composer.uploadPreparing",uploading:"composer.uploadUploading",
            finalizing:"composer.uploadFinalizing",error:"composer.uploadFailed"} as const)[progress.status],{percent:progress.percent})}</small></span>
      <Button variant="ghost" size="icon-sm" disabled={action.pending}
        onClick={()=>{upload.reset();resetAttempt();}} aria-label={t(isUploading ? "composer.uploadCancelAria":"composer.removeAttachment")}><X/></Button>
    </div>}
    {offering && <MentionPicker candidates={candidates} highlight={highlight} onHighlight={move} onSelect={select} loading={searching}/>}
    <div className="chat-draft">
      {files && <><input type="file" hidden ref={fileInput} onChange={e=>{attach(e.target.files?.[0]);e.target.value="";}}/>
        <Button size="icon" variant="ghost" aria-label={t("composer.attachFile")} disabled={action.pending || isUploading || !!asset}
          onClick={()=>fileInput.current?.click()}><Paperclip/></Button></>}
      <textarea dir="auto" rows={2} ref={draft} value={body} readOnly={action.pending}
        aria-label={t(replyId?"composer.ariaReply":channel?"composer.ariaChannel":"composer.ariaOther",{name:channelTitle})}
        placeholder={t(replyId?"composer.replyPlaceholder":channel?"composer.messageChannel":"composer.messageOther",{name:channelTitle})}
        aria-autocomplete="list" aria-controls={offering?"mention-results":undefined}
        aria-activedescendant={offering && candidates[highlight]?"mention-"+highlight:undefined}
        onChange={e=>update(e.target.value,e.target.selectionStart)}
        onPaste={e=>{if(files && e.clipboardData.files.length){e.preventDefault();attach(e.clipboardData.files[0]);}}}
        onBlur={()=>lookup(null)} onClick={e=>lookup(mentionAt(body,e.currentTarget.selectionStart))}
        onKeyDown={e=>{
          if(e.nativeEvent.isComposing || action.pending) return;
          if(e.key==="Escape") {if(offering) lookup(null);else onClearReply?.();return;}
          if(offering && candidates.length && ["ArrowUp","ArrowDown"].includes(e.key)) {
            e.preventDefault();
            const i = (highlight+candidates.length+(e.key==="ArrowUp"?-1:1))%candidates.length;
            move(i);document.getElementById("mention-"+i)?.scrollIntoView({block:"nearest"});return;
          }
          if(e.key==="Enter" && !e.shiftKey) {
            e.preventDefault();if(offering && candidates[highlight])select(candidates[highlight]);else if(!offering)send();
          }
        }}/>
      <Button type="submit" size="icon" aria-label={t("composer.sendMessage")} disabled={!ready}><Send/></Button>
    </div>
    <small>{t(replyId?"composer.hintReply":"composer.hintDefault")}</small>
    {!!action.error && <Button size="sm" variant="outline" disabled={!ready} onClick={send}>{t("composer.sendFailedRetry")}</Button>}
  </form>;
}
