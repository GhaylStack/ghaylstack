import {useState} from "react";
import {Link} from "react-router-dom";
import {Wallet} from "lucide-react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {getMyWallet,getMyTopupRequests,createTopupRequest,topupStatusKey} from "@/api/wallet";
import {id} from "@/api/http";
import {useData,useAction,useFilters} from "@/hooks/data";
import {canRequestTopup,currencyStep} from "@/lib/regional";
import {TOPUP_STATUS_KEYS} from "@/lib/status-keys";
import {formatTimestamp} from "@/lib/list-helpers";
import {Empty,Pager,Panel,Result,Select,Table} from "@/components/shared";
import {EntityPageHeader} from "@/components/list";
import {MoneyAmount} from "@/components/ui/money-amount";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
export function WalletPage(){
  const {t} = useTranslation("subscription");
  const {filters,change,page,setPage} = useFilters({status:""});
  const [amount,setAmount] = useState("");
  const [note,setNote] = useState("");
  const wallet = useData(["wallet","me"],()=>getMyWallet());
  const requests = useData(["wallet","requests",filters,page],()=>getMyTopupRequests({
    pageNumber:page,pageSize:20,status:filters.status || undefined,
  }));
  const action = useAction("wallet");
  return <>
    <EntityPageHeader title={t("wallet.title")} icon={Wallet} description={t("wallet.description")}/>
    <Result query={wallet}>{data=>{
      const allowed = canRequestTopup(data.currency,data.supportsCurrencyAwareTopups);
      const ready = allowed && Number.isFinite(Number(amount)) && Number(amount)>0 && !action.pending;
      return <div className="columns">
        <Panel title={t("wallet.currentBalance")}>
          <h1><MoneyAmount amount={data.balance} currency={data.currency}/></h1>
          {data.balance<10 && <div className="notice warning">{t(data.balance<=0 ? "wallet.lowEmpty":"wallet.lowSoon")}</div>}
          {data.recentTransactions?.map(row=><div key={row.id} className="apart">
            <div><bdi>{row.description}</bdi><br/><small>{formatTimestamp(row.createdAtUtc)}</small></div>
            <MoneyAmount amount={row.amount} currency={data.currency}/></div>)}
        </Panel>
        <Panel title={t("wallet.requestTitle")}>
          {!allowed && <div className="notice warning" role="alert">{t("common:regional.currencyUnavailable")}</div>}
          {allowed && <form className="stack" onSubmit={e=>{
            e.preventDefault();if(!ready) return;
            void action.run(()=>createTopupRequest({amount:Number(amount),currency:data.currency,note:note.trim() || undefined}),()=>{
              setAmount("");setNote("");change({status:""});
              toast.success(t("wallet.toastRequested"),{description:t("wallet.toastRequestedDesc")});
            });
          }}>
            <label className="field">{t("wallet.amountLabel")}
              <input id="topup-amount" type="number" dir="ltr" required min={currencyStep(data.currency)} step={currencyStep(data.currency)}
                placeholder={t("wallet.amountPlaceholder")} value={amount} onChange={e=>setAmount(e.target.value)}/>
              <small>{t("wallet.amountHint",{currency:data.currency})}</small></label>
            <label className="field">{t("wallet.noteLabel")}
              <textarea id="topup-note" value={note} placeholder={t("wallet.notePlaceholder")} onChange={e=>setNote(e.target.value)}/></label>
            <Button type="submit" disabled={!ready}>{t(action.pending ? "wallet.submitting":"wallet.submit")}</Button>
          </form>}
        </Panel>
      </div>;
    }}</Result>
    <Panel title={t("wallet.requestsTitle")} action={<Select label={t("wallet.col.status")} value={filters.status}
      options={Object.entries(TOPUP_STATUS_KEYS).map(([key,value])=>[key,t(value)])} onChange={status=>change({status})}/>}>
      <Result query={requests}>{data=><>
        {data.items.length ? <Table headers={["requested","amount","status","invoice"].map(key=>t("wallet.col."+key))}>
          {data.items.map(row=>{
            const key = topupStatusKey(row.status);
            return <tr key={row.id}>
              <td><bdi>{formatTimestamp(row.createdAtUtc)}</bdi><p>{row.note}</p></td>
              <td><MoneyAmount amount={row.amount} currency={row.currency}/></td>
              <td><Badge variant={row.status==="Rejected" ? "danger":row.status==="Completed" ? "success":"info"}>{key ? t(key):row.status}</Badge>
                <p>{row.decisionNote}</p>{row.decidedAtUtc && <small>{formatTimestamp(row.decidedAtUtc)}</small>}</td>
              <td>{row.invoiceId ? <Link to={"/invoices/"+id(row.invoiceId)}>{t("wallet.viewInvoice")}</Link> : "—"}</td></tr>;
          })}
        </Table> : <Empty title={t("wallet.emptyTitle")} body={t("wallet.emptyBody")}/>}
        <Pager page={page} total={data.totalCount} change={setPage}/>
      </>}</Result>
    </Panel>
  </>;
}
