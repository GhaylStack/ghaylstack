import {useState} from "react";
import {useTranslation} from "react-i18next";
import {Monitor,RefreshCw} from "lucide-react";
import {toast} from "sonner";
import {getTenantSessions,adminRevokeUserSessionById,adminRevokeAllUserSessions,type UserSessionDto} from "@/api/sessions";
import {useAuth,useAccess} from "@/auth/use-auth";
import {useAction,useData,useDebounced,useFilters} from "@/hooks/data";
import {formatTimestamp} from "@/lib/list-helpers";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
import {Confirm,Empty,Pager,Result,Table} from "@/components/shared";
export function SessionsPage(){
  const {user} = useAuth();
  const can = useAccess();
  const {t} = useTranslation("system");
  const {filters,change,page,setPage} = useFilters({includeInactive:false,search:""});
  const search = useDebounced(filters.search);
  const params = {...filters,search,pageNumber:page,pageSize:50};
  const data = useData(["sessions","tenant",params],()=>getTenantSessions(params),true,30000);
  const [target,select] = useState<{row:UserSessionDto;all:boolean}>();
  const action = useAction("sessions");
  return <>
    <EntityPageHeader title={t("sessions.title")} icon={Monitor} description={t("sessions.description",{tenant:user?.tenant})}>
      <Button variant="outline" onClick={()=>void data.refetch()}><RefreshCw/>{t("sessions.refresh")}</Button>
    </EntityPageHeader>
    <div className="filters">
      <EntitySearch value={filters.search} onChange={search=>change({search})} placeholder={t("sessions.searchPlaceholder")}/>
      <div className="tabs" role="group" aria-label={t("sessions.filter.visibility")}>
        {[false,true].map(includeInactive=><button type="button" key={String(includeInactive)}
          aria-pressed={filters.includeInactive===includeInactive} onClick={()=>change({includeInactive})}>
          {t(includeInactive ? "sessions.filter.includeInactive":"sessions.filter.liveOnly")}</button>)}
      </div>
    </div>
    <Result query={data}>{result=><>
      <div className="actions">
        <strong aria-live="polite">{t("sessions.found",{count:result.totalCount})}</strong>
        <Badge variant="success">{t("sessions.stats.active",{n:filters.includeInactive ? result.items.filter(row=>row.isActive).length : result.totalCount})}</Badge>
        <Badge>{t("sessions.stats.users",{n:new Set(result.items.map(row=>row.userId)).size})}</Badge>
        <Badge>{t("sessions.stats.mobile",{n:result.items.filter(row=>/mobile/i.test(row.deviceType ?? "")).length})}</Badge>
      </div>
      {result.items.length ? <Table headers={["user","device","ip","lastActivity","actions"].map(name=>t("sessions.col."+name))}>
        {result.items.map(row=><tr key={row.id}>
          <td><bdi>{row.userName || row.userEmail || t("sessions.unknownUser")}</bdi>
            {row.isCurrentSession && <Badge variant="brand">{t("sessions.badge.you")}</Badge>}
            {!row.isActive && <Badge>{t("sessions.badge.inactive")}</Badge>}</td>
          <td><bdi>{[[row.browser || t("sessions.unknownBrowser"),row.browserVersion].filter(Boolean).join(" "),[row.operatingSystem,row.osVersion].filter(Boolean).join(" "),row.deviceType].filter(Boolean).join(" · ")}</bdi></td>
          <td><bdi>{row.ipAddress || "—"}</bdi></td><td><bdi>{formatTimestamp(row.lastActivityAt)}</bdi></td>
          <td>{can("Sessions.RevokeAll") && !row.isCurrentSession && row.isActive && row.userId && <div className="vertical">
            <Button variant="outline" onClick={()=>select({row,all:false})}>{t("sessions.revoke")}</Button>
            {row.userId!==user?.id && <Button variant="ghost" onClick={()=>select({row,all:true})}>{t("sessions.revokeAllTitle")}</Button>}</div>}</td>
        </tr>)}
      </Table> : <Empty title={t(search ? "sessions.empty.foundTitle":"sessions.empty.activeTitle")} body={t("sessions.empty.body")}/>}
      <Pager page={page} total={result.totalCount} totalPages={result.totalPages} size={50} change={setPage}/>
    </>}</Result>
    {target && can("Sessions.RevokeAll") && <Confirm title={t(target.all ? "sessions.revokeAllTitle":"sessions.revoke")} pending={action.pending}
      close={()=>select(undefined)} act={()=>void action.run(async()=>{
        const {row,all}=target;
        if(all) return (await adminRevokeAllUserSessions(row.userId!)).revokedCount;
        await adminRevokeUserSessionById(row.userId!,row.id);
        return 1;
      },count=>{select(undefined);toast.success(t("sessions.toast.revokedAll",{count}));})}>
      <bdi>{target.row.userName || target.row.userEmail}</bdi><small>{target.row.ipAddress}</small>
    </Confirm>}
  </>;
}
