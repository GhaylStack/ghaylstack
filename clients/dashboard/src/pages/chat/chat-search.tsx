import {useState} from "react";
import {useTranslation} from "react-i18next";
import {searchMessages} from "@/api/chat";
import {useData,useDebounced} from "@/hooks/data";
import {Busy,Modal,Pager,Result} from "@/components/shared";
import {shortDateTime} from "./chat-utils";
export function ChatSearchOverlay({ channelId, onClose, onJump, }: {
    channelId: string;
    onClose: () => void;
    onJump: (messageId: string) => void;
}): import("react").JSX.Element {
  const {t} = useTranslation("chat");
  const [text,change] = useState("");
  const [page,move] = useState(1);
  const q = useDebounced(text.trim());
  const current = q===text.trim();
  const search = useData(["chat","search",channelId,q,page],()=>searchMessages({q,channelId,page,pageSize:50}),current && !!q);
  return <Modal open title={t("page.searchMessages")} close={onClose}>
    <input type="search" autoComplete="off" aria-label={t("search.placeholder")} placeholder={t("search.placeholder")}
      value={text} onChange={e=>{change(e.target.value);move(1);}}/>
    {!current || search.isLoading ? <Busy text={t("search.searching")}/> : !q ? <small>{t("search.footerEsc")}</small> :
      <Result query={search}>{rows=>{
        const matches = rows.filter(row=>row.channelId===channelId && !row.deletedAtUtc);
        return <>
          {!matches.length && <p role="status">{t("search.noMatches",{term:q})}</p>}
          {matches.map(item=><button className="chat-match" key={item.id} onClick={()=>{onClose();onJump(item.id);}}>
            <small>{shortDateTime(item.createdAtUtc)}</small><bdi>{item.body || t("pinned.noText")}</bdi>
          </button>)}
          <small>{t("search.footer",{count:matches.length})}</small>
          {(page>1 || rows.length===50) && <Pager page={page} change={move} size={50} total={(page-1)*50+rows.length+Number(rows.length===50)}/>}
        </>;
      }}</Result>}
  </Modal>;
}
