import {useTranslation} from "react-i18next";
import {useLocation,useNavigate} from "react-router-dom";
import {toast} from "sonner";
import {useAuth,useAccess} from "@/auth/use-auth";
import {useRealtimeEvent} from "@/realtime/realtime-context";
import {type MessageDto,listMyChannels} from "@/api/chat";
import {id} from "@/api/http";
import {refresh,useData} from "@/hooks/data";
export function ChatGlobalNotifier() {
  const {user} = useAuth();
  const can = useAccess();
  const {t} = useTranslation("notifications");
  const {pathname} = useLocation();
  const navigate = useNavigate();
  const allowed = can("Chat.Channels.View");
  const channels = useData(["chat","channels",1],()=>listMyChannels(),allowed);
  useRealtimeEvent<MessageDto & {message?:MessageDto}>("ChatMessageCreated",payload=>{
    if (!allowed || !payload) return;
    const message = payload.message ?? payload;
    const channel = channels.data?.find(row=>row.id===message.channelId);
    void refresh("chat");
    if (!channel || message.authorUserId===user?.id || pathname==="/chat/"+id(channel.id) ||
        (pathname==="/chat" && channel.id===channels.data?.[0]?.id)) return;
    toast(channel.name || t(channel.type==="DirectMessage" ? "toast.directMessage":"toast.groupChat"),{
      id:"chat-"+message.id,description:message.body?.slice(0,160) || t("toast.emptyBody"),
      action:{label:t("toast.openConversation"),onClick:()=>void navigate("/chat/"+id(channel.id))},
    });
  });
  return null;
}
