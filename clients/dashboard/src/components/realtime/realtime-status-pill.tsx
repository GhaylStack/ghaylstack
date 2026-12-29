import {useTranslation} from "react-i18next";
import {cn} from "@/lib/cn";
import {useRealtime} from "@/realtime/realtime-context";
export function RealtimeStatusPill({ className, announce, }: {
    className?: string;
    announce?: boolean;
}): import("react").JSX.Element {
  const {t} = useTranslation();
  const {status} = useRealtime();
  const label = t("realtimeStatus."+(status==="connected" ? "live" : status==="connecting" || status==="reconnecting" ? status : "offline"));
  return <span className={cn("status-pill",status,className)} title={t("realtimeStatus.title",{label})}
    aria-live={announce ? "polite" : "off"}><i className="dot"/>{label}</span>;
}
