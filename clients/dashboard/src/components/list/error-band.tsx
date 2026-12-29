import {useTranslation} from "react-i18next";
import {AlertCircle} from "lucide-react";
export function ErrorBand({ message }: {
    message: string;
}): import("react").JSX.Element {
  const {t} = useTranslation();
  return <div className="notice error" role="alert"><AlertCircle aria-hidden="true"/>
    <div className="vertical"><strong>{t("errorBand.failure")}</strong><span>{message}</span></div>
  </div>;
}
