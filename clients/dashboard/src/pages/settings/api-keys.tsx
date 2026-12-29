import {useTranslation} from "react-i18next";
import {Button} from "@/components/ui/button";
import {Empty,Panel} from "@/components/shared";
export function ApiKeysSettings() {
  const {t} = useTranslation("settings");
  return <Panel title={t("apiKeys.title")} body={t("apiKeys.description")}>
    <Empty title={t("apiKeys.emptyTitle")} body={t("apiKeys.emptyBody")} action={
      <Button asChild><a href="https://github.com/ghaylstack/dotnet-starter-kit" rel="noopener noreferrer" target="_blank">
        {t("apiKeys.viewRoadmap")}</a></Button>}/>
  </Panel>;
}
