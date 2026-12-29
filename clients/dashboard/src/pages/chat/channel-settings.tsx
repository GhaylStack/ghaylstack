import { type ChannelDto } from "@/api/chat";

import {useState} from "react";
import {useTranslation} from "react-i18next";
import {useNavigate} from "react-router-dom";
import {toast} from "sonner";
import {UserMinus} from "lucide-react";
import {addChannelMembers,archiveChannel,removeChannelMember,updateChannel,type ChannelMemberDto} from "@/api/chat";
import {useAccess} from "@/auth/use-auth";
import {useUserDisplay} from "@/lib/use-user-display";
import {useAction} from "@/hooks/data";
import {Avatar} from "@/components/ui/avatar";
import {Button} from "@/components/ui/button";
import {Modal,Confirm} from "@/components/shared";
import {PersonSearch} from "./people";

function Member({member,mine,remove}:{member:ChannelMemberDto;mine:boolean;remove?:(name:string)=>void}) {
  const {t} = useTranslation("chat");
  const {name,imageUrl} = useUserDisplay(member.userId);
  return <div className="row">
    <Avatar size="sm" name={name} src={imageUrl}/><bdi>{name}</bdi>
    {mine && <small>{t("settings.you")}</small>}
    {member.role==="Admin" && <span className="badge tone-brand">{t("settings.admin")}</span>}
    {!mine && remove && <button className="icon" aria-label={t("settings.removeAria",{name})} onClick={()=>remove(name)}><UserMinus/></button>}
  </div>;
}
export function ChannelSettingsDialog({ open, onOpenChange, channel, selfUserId, }: {
    open: boolean;
    onOpenChange: (v: boolean) => void;
    channel: ChannelDto;
    selfUserId?: string;
}): import("react").JSX.Element {
  const {t} = useTranslation("chat");
  const can = useAccess();
  const navigate = useNavigate();
  const action = useAction("chat");
  const [confirm,setConfirm] = useState<"leave"|"archive"|{id:string;name:string}>();
  const admin = !!selfUserId && (channel.createdByUserId===selfUserId ||
    channel.members.some(member=>member.userId===selfUserId && member.role==="Admin") || can("Chat.Channels.ManageAll"));
  const edit = admin && can("Chat.Channels.Create") && channel.type==="Channel";
  const leave = channel.members.some(member=>member.userId===selfUserId);
  const dismiss = ()=>{setConfirm(undefined);onOpenChange(false);};
  function remove() {
    if(!confirm || action.pending) return;
    if(typeof confirm==="object") {
      if (!admin || channel.type!=="Channel" || confirm.id===channel.createdByUserId || confirm.id===selfUserId) return;
      void action.run(()=>removeChannelMember(channel.id,confirm.id),()=>{
        toast.success(t("settings.toastMemberRemoved"));setConfirm(undefined);
      });
      return;
    }
    const archive = confirm==="archive";
    if ((archive && !edit) || (!archive && (!leave || !selfUserId))) return;
    void action.run(()=>archive?archiveChannel(channel.id):removeChannelMember(channel.id,selfUserId!),()=>{
      toast.success(t(archive?"settings.toastArchived":"settings.toastLeft"));dismiss();void navigate("/chat",{replace:true});
    });
  }
  return <Modal open={open} close={dismiss} title={t("settings.title")} description={t("settings.description")} locked={action.pending} sheet>
    {edit && <form className="stack" onSubmit={e=>{
      e.preventDefault();
      const data = new FormData(e.currentTarget);
      const name = String(data.get("name")||"").trim();
      if(name) void action.run(()=>updateChannel({channelId:channel.id,name,
        description:String(data.get("description")||"").trim()||null,isPrivate:data.has("private")}),()=>toast.success(t("settings.toastUpdated")));
    }}>
      <h3>{t("settings.general")}</h3>
      <label className="field">{t("settings.nameLabel")}
        <input name="name" defaultValue={channel.name||""} required pattern=".*\S.*" placeholder={t("rail.namePlaceholder")}/></label>
      <label className="field">{t("settings.descLabel")}
        <textarea name="description" defaultValue={channel.description||""} placeholder={t("settings.descPlaceholder")}/></label>
      <label className="row"><input type="checkbox" name="private" defaultChecked={channel.isPrivate}/>{t("settings.privateLabel")}</label>
      <small>{t("settings.privateHint")}</small>
      <Button type="submit" disabled={action.pending}>{t("settings.saveChanges")}</Button>
    </form>}
    <h3>{t("settings.members")}</h3>
    {channel.members.map(member=><Member key={member.userId} member={member} mine={member.userId===selfUserId}
      remove={admin && !action.pending && channel.type==="Channel" && member.userId!==channel.createdByUserId ?
        name=>setConfirm({id:member.userId,name}):undefined}/>)}
    {admin && channel.type==="Channel" && can("Users.View") &&
      <PersonSearch adding exclude={channel.members.map(member=>member.userId)} disabled={action.pending}
        pick={userId=>void action.run(()=>addChannelMembers(channel.id,[userId]),()=>toast.success(t("settings.toastMemberAdded")))}/>}
    {channel.type==="Channel" && (leave || edit) && <>
      <h3>{t("settings.danger")}</h3>
      {leave && <div className="section-heading"><p>{t("settings.leaveHint")}</p>
        <Button variant="outline" disabled={action.pending} onClick={()=>setConfirm("leave")}>{t("settings.leave")}</Button></div>}
      {edit && <div className="section-heading"><p>{t("settings.archiveHint")}</p>
        <Button variant="destructive" disabled={action.pending} onClick={()=>setConfirm("archive")}>{t("settings.archive")}</Button></div>}
    </>}
    {confirm && <Confirm title={typeof confirm==="object" ? t("settings.removeConfirm",{name:confirm.name}) :
        t(confirm==="archive" ? "settings.archiveConfirm":"settings.leaveConfirm")}
      pending={action.pending} close={()=>setConfirm(undefined)} act={remove}
      label={typeof confirm==="object" ? t("settings.removeAria",{name:confirm.name}) : t(confirm==="archive" ? "settings.archive":"settings.leave")}/>}
  </Modal>;
}
