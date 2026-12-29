import {useEffect,useState} from "react";
import {useTranslation} from "react-i18next";
import {env} from "@/env";
import {Modal,Busy} from "../shared";
import {ErrorBand} from "../list";

type DemoAccount = {
  firstName:string;lastName:string;tenant:string;tenantLabel:string;email:string;password:string;
  tier:"tenant-admin"|"manager"|"support"|"basic";persona:string;
};
type Tenant = {tenant:string; tenantLabel:string; blurb?:string; accounts:DemoAccount[]};
const fixtures = import.meta.env.DEV
  ? import.meta.glob<{DEMO_ACCOUNT_GROUPS:Tenant[]}>("../../pages/login.demo-accounts.ts") : null;

export function DemoAccountsDialog({open,onOpenChange,onPick}:{
  open:boolean;onOpenChange:(open:boolean)=>void;onPick:(account:DemoAccount)=>void;
}) {
  const {t} = useTranslation("auth");
  const [data,setData] = useState<Tenant[]>();
  const [selected,setSelected] = useState<string>();
  useEffect(() => {
    if (!open || !env.demoMode || !fixtures) return;
    const source = Object.values(fixtures)[0];
    let active = true;
    void (source ? source().then(file=>file.DEMO_ACCOUNT_GROUPS):Promise.resolve([]))
      .then(groups=>{if(active)setData(groups);}).catch(()=>{if(active)setData([]);});
    return ()=>{active=false;};
  },[open]);
  const groups = data ?? [];
  const tenant = groups.find(group=>group.tenant===selected) ?? groups[0];
  return <Modal open={open && env.demoMode} close={()=>onOpenChange(false)} title={t("demo.title")} description={t("demo.subtitle")} className="wider">
    <span className="badge">{t("demo.liveDemo")}</span>
    {!data ? <Busy/> : !tenant ? <ErrorBand message={t("login.errorFallback")}/> :
      <div className="demo-columns">
        <nav aria-label={t("demo.tenantsAria")}>
          {groups.map(group=><button type="button" key={group.tenant} aria-pressed={group===tenant}
            onClick={()=>setSelected(group.tenant)}>{group.tenantLabel}</button>)}
        </nav>
        <section><h3>{tenant.tenantLabel}</h3>{tenant.blurb && <p dir="auto">{tenant.blurb}</p>}<small>{t("demo.userCount",{count:tenant.accounts.length})}</small>
          {tenant.accounts.map(account=><button className="record" type="button" key={account.email}
            disabled={account.tenant.toLowerCase()==="root"} onClick={()=>{if(account.tenant.toLowerCase()!=="root")onPick(account);}}>
            <span className="vertical"><bdi>{account.firstName} {account.lastName}</bdi><small dir="ltr">{account.email}</small></span>
            {account.persona && <small dir="auto">{account.persona}</small>}</button>)}
        </section>
      </div>}
    {tenant?.tenant.toLowerCase()==="root" && <small>{t("demo.operatorOnly")}</small>}<small>{t("demo.demoOnly")} {t("demo.resets")}</small>
  </Modal>;
}
