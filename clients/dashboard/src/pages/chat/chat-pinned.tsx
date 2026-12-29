import {useState} from "react";
import {useTranslation} from "react-i18next";
import {Pin} from "lucide-react";
import {listPinnedMessages} from "@/api/chat";
import {useData} from "@/hooks/data";
import {Modal} from "@/components/shared";
import {shortDateTime} from "./chat-utils";
export function ChatPinnedBar({ channelId, onJump, }: {
    channelId: string;
    onJump: (messageId: string) => void;
}): import("react").JSX.Element | null {
  const {t} = useTranslation("chat");
  const [open,show] = useState(false);
  const pins = useData(["chat","pinned",channelId],()=>listPinnedMessages(channelId));
  const visible = pins.data?.filter(message=>message.channelId===channelId && !message.deletedAtUtc) ?? [];
  const count = visible.length;
  if(!count) return null;
  return <>
    <button className="row chat-pin" onClick={()=>show(true)} aria-label={t("pinned.countAria",{count})}>
      <Pin/>{t("pinned.bar",{count})}
    </button>
    {open && <Modal open close={()=>show(false)} title={t("pinned.panelTitle")}>
      {visible.map(item=>{
        const files = item.attachments?.length || 0;
        return <button className="chat-match" key={item.id} onClick={()=>{show(false);onJump(item.id);}}>
          <small>{shortDateTime(item.pinnedAtUtc || item.createdAtUtc)}</small>
          <bdi>{item.body || (files ? t(files>1 ? "pinned.attachmentMore":"pinned.attachment",{
            name:item.attachments[0].originalFileName,count:files-1}) : t("pinned.noText"))}</bdi>
        </button>;
      })}
    </Modal>}
  </>;
}
