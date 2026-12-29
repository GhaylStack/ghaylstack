import {useEffect,useState} from "react";
import {Bell,CheckCheck} from "lucide-react";
import {useTranslation} from "react-i18next";
import {Link,useNavigate} from "react-router-dom";
import {getUnreadCount,listNotifications,markAllNotificationsRead,markNotificationRead,type NotificationDto} from "@/api/notifications";
import {useAccess} from "@/auth/use-auth";
import {internalPath} from "@/auth/links";
import {useAction,useData} from "@/hooks/data";
import {formatRelative} from "@/lib/list-helpers";
import {Modal,Result,Empty} from "../shared";
import {Button} from "../ui/button";
export function NotificationBell(){
  const {t} = useTranslation("notifications");
  const can = useAccess();
  const allowed = can("Notifications.Inbox.View");
  const [open,setOpen] = useState(false);
  const navigate = useNavigate();
  const unread = useData(["notifications","unread"],()=>getUnreadCount(),allowed,60_000);
  const list = useData(["notifications","latest"],()=>listNotifications({pageSize:30}),allowed && open);
  const action = useAction("notifications");
  const count = unread.data ?? 0;
  useEffect(()=>{
    if (!allowed) return;
    const show=()=>setOpen(true);
    window.addEventListener("dashboard:bell",show);
    return ()=>window.removeEventListener("dashboard:bell",show);
  },[allowed]);
  if (!allowed) return null;
  function visit(row:NotificationDto) {
    const go = () => {
      if (row.link && internalPath(row.link)===row.link) {
        setOpen(false);
        void navigate(row.link);
      }
    };
    if (row.readAtUtc || !can("Notifications.Inbox.MarkRead")) go();
    else void action.run(()=>markNotificationRead(row.id),go);
  }
  return <>
    <button type="button" className="icon counter" aria-label={count ? t("bell.ariaUnread",{count}):t("bell.aria")}
      title={t("bell.title")} aria-expanded={open} onClick={()=>setOpen(true)}>
      <Bell/>{count>0 && <span>{count}</span>}</button>
    <Modal open={open} close={()=>setOpen(false)} title={t("header.title")} sheet
      description={count ? t("header.summary",{unread:count,loaded:list.data?.length ?? 0}) : t("header.allCaughtUp")}>
      <div className="apart">
        <Button variant="soft" disabled={!can("Notifications.Inbox.MarkRead") || !count || action.pending} onClick={()=>void action.run(markAllNotificationsRead)}>
          <CheckCheck/>{t("markAllRead")}</Button>
        <Link to="/settings/notifications" onClick={()=>setOpen(false)}>{t("settings")}</Link></div>
      <Result query={list}>{rows=>rows.length ? <div>
        {rows.slice(0,30).map(row=><button type="button" key={row.id} disabled={action.pending}
          className={"record vertical "+(!row.readAtUtc ? "unread":"")} onClick={()=>visit(row)}>
          <strong dir="auto">{row.title}</strong><span dir="auto">{row.body}</span>
          <small>{formatRelative(row.createdAtUtc)}</small></button>)}
      </div> : <Empty title={t("empty")}/>}</Result>
    </Modal>
  </>;
}
