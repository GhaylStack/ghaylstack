import {useState} from "react";
import {useTranslation} from "react-i18next";
import {X,TriangleAlert} from "lucide-react";
import {getMyStatus} from "@/api/billing";
import {formatDate} from "@/lib/list-helpers";
import {useData} from "@/hooks/data";
export function ExpiryBanner() {
  const {t} = useTranslation();
  const {data,dataUpdatedAt} = useData(["tenant-status"],()=>getMyStatus(),true,300000,300000);
  const [dismissed,dismiss] = useState("");
  if(!data) return null;
  const expired = data.expiryState==="Expired";
  const grace = data.expiryState==="InGrace";
  const until = grace ? data.graceEndsUtc : data.validUpto;
  const days = Math.max(0,Math.ceil((Date.parse(until)-dataUpdatedAt)/86400000));
  const key = [data.id,data.expiryState,until].join("-");
  if(!expired && (dismissed===key || (!grace && !(data.expiryState==="Active" && days<=7)))) return null;
  const count = Number.isFinite(days) ? t("expiryBanner.days",{count:days}) : t("expiryBanner.graceSoon");
  return <div role="alert" className={"notice "+(expired ? "error":"warning")}>
    <TriangleAlert/><span>{expired ? t("expiryBanner.expired") :
      t(grace ? "expiryBanner.grace" : "expiryBanner.nearing",{days:count,date:formatDate(until)})}</span>
    {!expired && <button type="button" className="icon push" aria-label={t("expiryBanner.dismissNotice")} onClick={()=>dismiss(key)}><X/></button>}
  </div>;
}
