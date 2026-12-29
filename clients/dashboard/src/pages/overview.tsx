import {useState} from "react";
import {Link} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {Activity,Calendar,ChartPie,Package,Palette,ShieldCheck,UserRound,Users,Wallet,X} from "lucide-react";
import {useAuth,useAccess} from "@/auth/use-auth";
import {getMyStatus,getMySubscription,getUsageSnapshots} from "@/api/billing";
import {getReadiness} from "@/api/health";
import {auditPredicate,listAudits} from "@/api/audits";
import {read,write} from "@/lib/storage";
import {formatDate,formatNumber,formatRelative} from "@/lib/list-helpers";
import {regionalHour} from "@/lib/regional";
import {useSse} from "@/sse/sse-context";
import {useData} from "@/hooks/data";
import {Usage} from "@/components/billing";
import {Empty,Panel,Result} from "@/components/shared";
import {EntityDetailStat} from "@/components/list";

export function OverviewPage() {
  const {t} = useTranslation("overview");
  const {user} = useAuth();
  const can = useAccess();
  const billing = can("Billing.View");
  const audit = can("AuditTrails.View");
  const {status,eventCount,events} = useSse();
  const [now] = useState(()=>new Date());
  const [skipped,setSkipped] = useState(false);
  const {data:tenant} = useData(["tenant-status"],()=>getMyStatus(),true,300000,300000);
  const plan = useData(["subscription"],()=>getMySubscription(),billing);
  const usage = useData(["usage",""],()=>getUsageSnapshots(),billing);
  const health = useData(["health"],getReadiness);
  const audits = useData(["audits","overview"],signal=>listAudits({
    pageNumber:1,pageSize:5,fromUtc:new Date(Date.now()-86400000).toISOString(),
  },signal),audit);
  const hour = regionalHour(now);
  const period = hour<12 ? "morning":hour<18 ? "afternoon":"evening";
  const key = "GhaylStack.firstrun.dismissed:"+tenant?.id;
  const deadline = tenant?.expiryState==="InGrace" ? tenant.graceEndsUtc:tenant?.validUpto;
  const days = deadline ? Math.max(0,Math.ceil((Date.parse(deadline)-now.valueOf())/86400000)) : NaN;
  const name = user?.name || user?.email || t("operator");
  const shortcuts = [
    {to:"/identity/users",icon:Users,show:can("Users.View") && can("Users.Create"),quick:"inviteUsers",tile:"team"},
    {to:"/catalog/products",icon:Package,show:can("Catalog.Products.View"),quick:"browseCatalog",tile:"catalog"},
    {to:"/subscription",icon:Wallet,show:billing,quick:"subscription",tile:"plan"},
    {to:"/activity",icon:Activity,show:true,quick:"liveActivity",tile:"watch"},
  ].filter(item=>item.show);
  const personal = [
    {to:"/settings/profile",icon:UserRound,quick:"profile",tile:""},
    {to:"/settings/security",icon:ShieldCheck,quick:"security",tile:""},
    {to:"/settings/appearance",icon:Palette,quick:"appearance",tile:""},
  ];
  const links = (first:boolean)=><div className="tiles quick">{[...shortcuts,...personal].slice(0,4).map(({to,icon:Icon,quick,tile},index)=>{
    const root = first ? "firstRun.tile."+tile : "quick."+quick;
    return <Link className="panel vertical" key={to} to={to}>
      <Icon/>{first && <small>{t("firstRun.step",{step:index+1})}</small>}
      <strong>{t(tile ? root+".title":"settings:tab."+quick+".label")}</strong>
      <p>{t(tile ? root+".description":"settings:tab."+quick+".hint")}</p>
    </Link>;
  })}</div>;
  return <>
    <header className="page-heading"><div><small>{tenant?.name || user?.tenant}</small>
      <h1>{t("greeting."+period,{name})}</h1></div><bdi>{formatDate(now.toISOString())}</bdi></header>
    {tenant?.id && !skipped && read(key)!=="true" &&
      <Panel title={t("firstRun.welcome",{name:tenant.name})} body={t("firstRun.subtitle")} action={
        <button type="button" className="icon" aria-label={t("firstRun.dismissAria")} title={t("firstRun.skipTitle")}
          onClick={()=>{write(key,"true");setSkipped(true);}}><X/></button>}>{links(true)}</Panel>}
    <div className="metrics">
      <EntityDetailStat icon={Wallet} label={t("stat.plan")} value={billing ? plan.data?.planKey || t(plan.isPending ? "stat.unavailable":"stat.noSubscription") : t("usage.noAccessShort")}/>
      <EntityDetailStat icon={Calendar} label={t("stat.validFor")} value={tenant?.expiryState==="Expired" ? t("validity.expired") :
        Number.isFinite(days) ? <>{t("common:expiryBanner.days",{count:days})}
          {tenant?.expiryState==="InGrace" && deadline && <small>{t("validity.graceEnds",{date:formatDate(deadline)})}</small>}</> : t("validity.statusUnavailable")}/>
      <EntityDetailStat icon={ChartPie} label={t("stat.resources")} value={!billing ? t("usage.noAccessShort") : usage.data ? formatNumber(usage.data.length) : "—"}/>
      <EntityDetailStat icon={Activity} label={t("stat.liveEvents")} value={formatNumber(eventCount)}/>
    </div>
    <div className="columns">
      <Panel title={t("section.recentAudits")} body={t("section.recentAuditsDesc")} action={audit && <Link to="/system/audits">{t("seeAll")}</Link>}>
        {audit ? <Result query={audits}>{data=>data.items.length ? data.items.slice(0,5).map(row=>
          <div key={row.id} className="apart"><div className="vertical"><strong>{auditPredicate(row)}</strong>
            {row.source && <bdi dir="ltr" className="mono">{row.source}</bdi>}
            <small>{row.userName || t("audits.systemActor")}</small></div><small>{formatRelative(row.occurredAtUtc)}</small></div>) :
          <Empty title={t("audits.emptyTitle")} body={t("audits.emptyBody")}/>}</Result> :
          <Empty title={t("audits.noAccessTitle")} body={t("audits.noAccessBody")}/>}
      </Panel>
      <Panel title={t("section.usage")} body={t("section.usageDesc")}>
        {billing ? <Result query={usage}>{rows=><Usage rows={rows}/>}</Result> :
          <Empty title={t("usage.noAccessTitle")} body={t("usage.noAccessBody")}/>}
      </Panel>
      <Panel title={t("section.systemStatus")} action={<Link to="/system/health">{t("open")}</Link>}>
        <Result query={health}>{probe=><div className="apart"><strong>{t("health:status."+probe.status)}</strong>
          <small>{t("health:http",{code:probe.httpStatus})}</small></div>}</Result>
        <p>{t("connState."+status)}</p>
      </Panel>
      <Panel title={t("section.liveFeed")} action={<Link to="/activity">{t("viewActivity")}</Link>}>
        {events.length ? events.slice(0,5).map((event,index)=><div key={event.id+index} className="apart">
          <bdi>{event.type}</bdi><small>{formatRelative(new Date(event.receivedAt).toISOString())}</small></div>) :
          <Empty title={t("liveFeed.emptyTitle")} body={t("liveFeed.emptyBody")}/>}
      </Panel>
    </div>
    <Panel title={t("section.quickActions")} body={t("section.quickActionsDesc")}>{links(false)}</Panel>
  </>;
}
