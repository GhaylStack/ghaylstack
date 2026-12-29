import {useTranslation} from "react-i18next";
import {Receipt} from "lucide-react";
import {getMyInvoices} from "@/api/billing";
import {useData,useFilters} from "@/hooks/data";
import {INVOICE_STATUS_KEYS} from "@/lib/status-keys";
import {InvoicesTable,period} from "@/components/billing";
import {EntityPageHeader,EntitySearch} from "@/components/list";
import {Empty,Pager,Result,Select} from "@/components/shared";
export function InvoicesPage(){
  const {t} = useTranslation("subscription");
  const {filters,change,page,setPage} = useFilters({status:"",month:"",term:""});
  const params = {status:filters.status || undefined,...period(filters.month),pageSize:20,pageNumber:page};
  const invoices = useData(["invoices",params],()=>getMyInvoices(params));
  return <>
    <EntityPageHeader title={t("invoices.title")} icon={Receipt} description={t("invoices.description")}/>
    <div className="filters">
      <EntitySearch value={filters.term} onChange={term=>change({term})} placeholder={t("invoices.searchPlaceholder")}/>
      <Select label={t("invoices.col.status")} options={Object.entries(INVOICE_STATUS_KEYS).map(([key,value])=>[key,t(value)])}
        value={filters.status} onChange={status=>change({status})}/>
      <label className="field">{t("invoiceDetail.row.period")}<input type="month" value={filters.month} onChange={e=>change({month:e.target.value})}/></label>
    </div>
    <Result query={invoices}>{data=>{
      const term = filters.term.trim();
      const rows = data.items.filter(row=>row.invoiceNumber.toLowerCase().includes(term.toLowerCase()));
      return <>
        {term && !rows.length ? <Empty title={t("invoices.empty.foundTitle")} body={t("invoices.empty.foundBody",{term})}/> :
          <InvoicesTable rows={rows}/>}
        <small>{term ? t("invoices.matched",{count:rows.length}) : t("invoices.showing",{count:data.totalCount,shown:rows.length})}</small>
        <Pager total={data.totalCount} totalPages={data.totalPages} page={page} change={setPage}/>
      </>;
    }}</Result>
  </>;
}
