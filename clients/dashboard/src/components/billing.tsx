import {useTranslation} from "react-i18next";
import {Link} from "react-router-dom";
import {invoiceStatusKey,type InvoiceDto,type UsageSnapshotDto} from "@/api/billing";
import {id} from "@/api/http";
import {formatDate,formatNumber} from "@/lib/list-helpers";
import {MoneyAmount} from "./ui/money-amount";
import {Badge} from "./ui/badge";
import {Empty,Table} from "./shared";
export function period(value:string) {
  const [year,month] = value.split("-").map(Number);
  return {periodYear:year || undefined,periodMonth:month || undefined};
}
export function InvoicesTable({rows}:{rows:InvoiceDto[]}) {
  const {t} = useTranslation("subscription");
  if(!rows.length) return <Empty title={t("invoices.empty.emptyTitle")} body={t("invoices.empty.emptyBody")}/>;
  return <Table headers={["number","status","dueDate","amount"].map(key=>t("invoices.col."+key))}>
    {rows.map(row=>{
      const key = invoiceStatusKey(row.status);
      return <tr key={row.id}>
        <td><Link to={"/invoices/"+id(row.id)}><bdi>{row.invoiceNumber}</bdi></Link></td>
        <td><Badge variant={row.status==="Paid" ? "success" : row.status==="Issued" ? "info":"default"}>{key ? t(key):row.status}</Badge></td>
        <td><bdi>{formatDate(row.dueAtUtc)}</bdi></td>
        <td><MoneyAmount amount={row.subtotalAmount} currency={row.currency}/></td>
      </tr>;
    })}
  </Table>;
}
export function Usage({rows}:{rows:UsageSnapshotDto[]}) {
  const {t} = useTranslation("subscription");
  if(!rows.length) return <Empty title={t("usage.emptyTitle")} body={t("usage.emptyBody")}/>;
  return <div className="stack">{rows.map(row=>
    <div key={row.id || row.resource} className="vertical">
      <div className="apart"><strong>{row.resource}</strong><bdi dir="ltr">{formatNumber(row.usedUnits)}{" / "}{formatNumber(row.limitUnits)}</bdi></div>
      {row.limitUnits>0 && <progress aria-label={row.resource} max={row.limitUnits} value={Math.min(row.limitUnits,row.usedUnits)}/>}
      {row.overage>0 && <small className="danger"><bdi>{"+"}{formatNumber(row.overage)}</bdi></small>}
    </div>)}</div>;
}
