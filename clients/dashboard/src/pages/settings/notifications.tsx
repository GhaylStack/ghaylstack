import {useTranslation} from "react-i18next";
import {useAccess} from "@/auth/use-auth";
import {Button} from "@/components/ui/button";
import {Empty,Panel} from "@/components/shared";
export function NotificationsSettings() {
  const {t} = useTranslation("settings");
  const can = useAccess();
  return <Panel title={t("notifications.title")} body={t("notifications.description")}>
    <Empty title={t("notifications.emptyTitle")} body={t("notifications.emptyBody")} action={can("Notifications.Inbox.View") &&
      <Button onClick={()=>window.dispatchEvent(new Event("dashboard:bell"))}>{t("notifications.openBell")}</Button>}/>
  </Panel>;
}
