import {useParams,Link} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {Download} from "lucide-react";
import {getMyInvoice,downloadInvoicePdf,invoiceStatusKey} from "@/api/billing";
import {useData,useAction} from "@/hooks/data";
import {formatDate,formatNumber,pad2} from "@/lib/list-helpers";
import {Empty,Panel,Result,Table} from "@/components/shared";
import {EntityDetailBack} from "@/components/list";
import {Button} from "@/components/ui/button";
import {MoneyAmount} from "@/components/ui/money-amount";
export function InvoiceDetailPage(){
  const {t} = useTranslation("subscription");
  const {id=""} = useParams();
  const invoice = useData(["invoices","detail",id],()=>getMyInvoice(id),!!id);
  const download = useAction();
  return <>
    <EntityDetailBack to="/invoices" label={t("invoiceDetail.back")}/>
    <Result query={invoice} missing={<Empty title={t("invoiceDetail.notFoundTitle")} body={t("invoiceDetail.notFoundBody")}
      action={<Link to="/invoices">{t("invoiceDetail.notFoundBack")}</Link>}/>}>{data=>{
      const status = invoiceStatusKey(data.status);
      return <>
        <div className="page-heading"><h1><bdi>{data.invoiceNumber}</bdi></h1>
          <Button disabled={download.pending} onClick={()=>void download.run(()=>downloadInvoicePdf(id,data.invoiceNumber))}>
            <Download/>{t(download.pending ? "invoiceDetail.preparing":"invoiceDetail.downloadPdf")}</Button></div>
        <Panel title={t("invoiceDetail.details")}>
          <dl className="facts">
            <dt>{t("invoiceDetail.row.status")}</dt><dd>{status ? t(status):data.status}</dd>
            <dt>{t("invoiceDetail.row.period")}</dt><dd><bdi>{data.periodYear}{"-"}{pad2(data.periodMonth)}</bdi></dd>
            <dt>{t("invoiceDetail.row.currency")}</dt><dd>{data.currency}</dd>
            {Object.entries({created:data.createdAtUtc,issued:data.issuedAtUtc,due:data.dueAtUtc,paid:data.paidAtUtc,voided:data.voidedAtUtc,
              periodStart:data.periodStartUtc,periodEnd:data.periodEndUtc}).map(([key,value])=>value &&
                <div className="fact" key={key}><dt>{t("invoiceDetail.row."+key)}</dt><dd><bdi>{formatDate(value)}</bdi></dd></div>)}
          </dl>
        </Panel>
        <Panel title={t("invoiceDetail.lineItems")}>
          {data.lineItems.length ? <Table headers={["description","qty","unitPrice","amount"].map(key=>t("invoiceDetail.col."+key))}>
            {data.lineItems.map(line=><tr key={line.id}><td dir="auto">{line.description}</td>
              <td>{formatNumber(line.quantity)}</td><td><MoneyAmount currency={data.currency} amount={line.unitPrice}/></td>
              <td><MoneyAmount currency={data.currency} amount={line.amount}/></td></tr>)}</Table> :
            <Empty title={t("invoiceDetail.noLineItems")} body={t("invoiceDetail.noLineItemsBody")}/>}
          <div className="apart"><strong>{t("invoiceDetail.total")}</strong><MoneyAmount currency={data.currency} amount={data.subtotalAmount}/></div>
          {data.notes && <p>{data.notes}</p>}
        </Panel>
      </>;
    }}</Result>
  </>;
}
