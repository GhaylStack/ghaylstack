import {useState} from "react";
import {useTranslation} from "react-i18next";
import {useNavigate} from "react-router-dom";
import {toast} from "sonner";
import {Copy,Paperclip} from "lucide-react";
import {findOrCreateDm,type MessageAttachmentDto} from "@/api/chat";
import {id} from "@/api/http";
import {useAccess,useAuth} from "@/auth/use-auth";
import {useAction} from "@/hooks/data";
import {formatBytes} from "@/hooks/use-file-upload";
import {useUserByUsername,userName} from "@/lib/use-user-display";
import {httpAsset} from "@/lib/branding-assets";
import {FilePreviewDialog} from "@/components/file/file-preview-dialog";
import {Button} from "@/components/ui/button";
import {Avatar} from "@/components/ui/avatar";
import {Busy,Modal} from "@/components/shared";

function Profile({username,close}:{username:string;close:()=>void}) {
  const {t} = useTranslation("chat");
  const {user} = useAuth();
  const can = useAccess();
  const navigate = useNavigate();
  const action = useAction("chat");
  const profile = useUserByUsername(username,true);
  const person = profile.resolved;
  const target = person?.id;
  const text = "@"+username;
  return <Modal open close={close} title={t("message.mentionTitle",{username})} locked={action.pending}>
    {profile.loading ? <Busy text={t("message.lookingUp")}/> :
      !person ? <p>{t(profile.error?"message.loadUserError":"message.userNotFound")}</p> :
      <div className="row">
        <Avatar size="lg" name={userName(person)} src={person.imageUrl}/>
        <span className="vertical"><bdi>{userName(person)}</bdi><small><bdi>{person.email}</bdi></small></span>
        {target===user?.id && <small>{t("message.thatsYou")}</small>}
      </div>}
    <div className="actions">
      <Button variant="outline" disabled={action.pending} onClick={()=>void action.run(()=>navigator.clipboard.writeText(text),
        ()=>toast.success(t("message.copied",{text})),()=>toast.error(t("message.copyFailed")))}><Copy/>{t("message.copyHandle",{username})}</Button>
      {target && target!==user?.id && can("Chat.Channels.Create") && <Button disabled={action.pending}
        onClick={()=>void action.run(()=>findOrCreateDm([target]),channel=>{close();void navigate("/chat/"+id(channel));})}>
        {t("message.openDm")}
      </Button>}
    </div>
  </Modal>;
}

export function Body({text}:{text?:string|null}) {
  const {t} = useTranslation("chat");
  const [profile,open] = useState("");
  return <div className="chat-copy" dir="auto">
    {text?.split(/(?<![\p{L}\p{N}_])(@[\p{L}\p{N}_-]+(?:\.[\p{L}\p{N}_-]+)*)/u).map((piece,index)=>
      index%2===0 ? piece : <button key={index} type="button" className="mention" dir="ltr" onClick={()=>open(piece.slice(1))}
        aria-label={t("message.mentionAria",{username:piece.slice(1)})}>{piece}</button>)}
    {profile && <Profile username={profile} close={()=>open("")}/>}
  </div>;
}

export function Attachment({asset}:{asset:MessageAttachmentDto}) {
  const [open,show] = useState(false);
  const link = !asset.fileAssetId && httpAsset(asset.url);
  const label = <><Paperclip/><bdi>{asset.originalFileName}</bdi><small dir="ltr">{formatBytes(asset.sizeBytes)}</small></>;
  if(!asset.fileAssetId) return link ?
    <a className="row chat-attachment" href={link.href} target="_blank" rel="noreferrer noopener">{label}</a> :
    <div className="row chat-attachment">{label}</div>;
  return <>
    <button type="button" className="row chat-attachment" onClick={()=>show(true)}>{label}</button>
    {open && <FilePreviewDialog fileAssetId={asset.fileAssetId} onClose={()=>show(false)}/>}
  </>;
}
