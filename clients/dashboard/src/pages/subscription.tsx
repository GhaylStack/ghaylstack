import {useState} from "react";
import {Link} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {CreditCard} from "lucide-react";
import {getMyInvoices,getMySubscription,getMyStatus,getUsageSnapshots} from "@/api/billing";
import {useData} from "@/hooks/data";
import {formatDate} from "@/lib/list-helpers";
import {InvoicesTable,period,Usage} from "@/components/billing";
import {EntityPageHeader} from "@/components/list";
import {Empty,Panel,Result} from "@/components/shared";
export function SubscriptionPage() {
  const {t,i18n} = useTranslation("subscription");
  const [month,choose] = useState("");
  const subscription = useData(["subscription"],()=>getMySubscription());
  const usage = useData(["usage",month],()=>getUsageSnapshots(period(month)));
  const recent = useData(["invoices","recent"],()=>getMyInvoices({pageNumber:1,pageSize:5}));
  const tenant = useData(["tenant-status"],()=>getMyStatus(),true,300000,300000);
  return <>
    <EntityPageHeader title={t("title")} description={t("description")} icon={CreditCard}/>
    <div className="columns">
      <Panel title={t("plan.title")}>
        <Result query={subscription}>{plan=>plan ? <>
          <div className="apart"><h2>{plan.planKey}</h2><span className="badge">
            {i18n.exists("subscription:plan.status."+plan.status) ? t("plan.status."+plan.status):plan.status}</span></div>
          <dl className="facts"><dt>{t("plan.started")}</dt><dd>{formatDate(plan.startUtc)}</dd>
            <dt>{t("plan.ends")}</dt><dd>{plan.endUtc ? formatDate(plan.endUtc):t("plan.openEnded")}</dd></dl>
          <small>{t("plan.changesNote")}</small>
        </> : <Empty title={t("plan.noneTitle")} body={t("plan.noneBody")}/>}</Result>
      </Panel>
      <Panel title={t("validity.title")}>
        <Result query={tenant}>{data=><>
          <strong>{!data.isActive ? t("validity.inactive") :
            t("validity.state."+(data.expiryState==="Active" ? "active":data.expiryState==="InGrace" ? "inGrace":data.expiryState==="Expired" ? "expired":"unknown"))}</strong>
          <dl className="facts"><dt>{t("validity.validUntil")}</dt><dd>{formatDate(data.validUpto)}</dd>
            {data.expiryState==="InGrace" && <><dt>{t("validity.graceEnds")}</dt><dd>{formatDate(data.graceEndsUtc)}</dd></>}</dl>
        </>}</Result>
      </Panel>
    </div>
    <Panel title={t("usage.title")} body={t("usage.description")} action={<label className="field">{t("invoiceDetail.row.period")}
      <input type="month" value={month} onChange={e=>choose(e.target.value)}/></label>}>
      <Result query={usage}>{rows=><Usage rows={rows}/>}</Result>
    </Panel>
    <Panel title={t("recent.title")} body={t("recent.description")} action={<Link to="/invoices">{t("recent.seeAll")}</Link>}>
      <Result query={recent}>{data=><InvoicesTable rows={data.items}/>}</Result>
    </Panel>
  </>;
}
