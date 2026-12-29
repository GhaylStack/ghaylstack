import {useTranslation} from "react-i18next";
import {Button} from "@/components/ui/button";
import {Empty,Panel} from "@/components/shared";
export function ApiKeysSettings() {
  const {t,i18n} = useTranslation("settings");
  const language = i18n.language==="ar-OM" ? "ar":"en";
  const roadmap = "https://github.com/GhaylStack/ghaylstack/blob/main/docs/"+language+"/roadmap.md";
  return <Panel title={t("apiKeys.title")} body={t("apiKeys.description")}>
    <Empty title={t("apiKeys.emptyTitle")} body={t("apiKeys.emptyBody")} action={
      <Button onClick={()=>window.open(roadmap,"_blank","noopener,noreferrer")}>{t("apiKeys.viewRoadmap")}</Button>}/>
  </Panel>;
}
