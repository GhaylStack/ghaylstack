import {useTranslation} from "react-i18next";
import {listMyChannels} from "@/api/chat";
import {useAccess} from "@/auth/use-auth";
import {useData} from "@/hooks/data";
export function ChatUnreadBadge() {
  const can = useAccess();
  const {t} = useTranslation("notifications");
  const allowed = can("Chat.Channels.View");
  const channels = useData(["chat","channels",1],()=>listMyChannels(),allowed);
  const count = channels.data?.reduce((sum,channel)=>sum+(channel.unreadCount || 0),0) ?? 0;
  return !allowed || !count ? null :
    <span className="badge tone-brand" aria-label={t("badge.ariaUnread",{count})}
      title={t("badge.titleUnread",{count})}>{count}</span>;
}
