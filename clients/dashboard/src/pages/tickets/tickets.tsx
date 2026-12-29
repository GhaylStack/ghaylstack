import {useState} from "react";
import {Link,useNavigate,useSearchParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {Ticket,Plus} from "lucide-react";
import {toast} from "sonner";
import {searchTickets,createTicket,TICKET_STATUSES,TICKET_PRIORITIES,type TicketPriority,type TicketStatus,type SearchTicketsParams} from "@/api/tickets";
import {id} from "@/api/http";
import {useAccess} from "@/auth/use-auth";
import {useAction,useData,useFilters,useDebounced} from "@/hooks/data";
import {PRIORITY_TONE,STATUS_TONE} from "@/lib/ticket-enums";
import {formatDateTimeMono} from "@/lib/list-helpers";
import {EntityPageHeader,EntitySearch,EntityStatusBadge} from "@/components/list";
import {UserPicker} from "@/components/identity/user-picker";
import {Button} from "@/components/ui/button";
import {Select,Modal,Result,Table,Pager,Empty} from "@/components/shared";
import {SlaMetricsPanel,PolicyManager} from "./sla";

function NewTicket({close}:{close:()=>void}) {
  const {t} = useTranslation("tickets");
  const navigate = useNavigate();
  const action = useAction("tickets");
  const [title,setTitle] = useState("");
  const [description,setDescription] = useState("");
  const [category,setCategory] = useState("");
  const [priority,setPriority] = useState<TicketPriority>("Medium");
  const [assignedToUserId,assign] = useState<string|null>(null);
  return <Modal open locked={action.pending} title={t("create.title")} close={close}>
    <form className="stack" onSubmit={event=>{
      event.preventDefault();
      if(title.trim()) void action.run(()=>createTicket({title:title.trim(),description:description.trim() || null,
        priority,assignedToUserId,category:category.trim() || undefined}),key=>{
        toast.success(t("create.toastOpened"));close();if(key) void navigate("/tickets/"+id(key));
      });
    }}>
      <label className="field">{t("create.fieldTitle")}<input value={title} required placeholder={t("create.placeholderTitle")} onChange={e=>setTitle(e.target.value)}/></label>
      <label className="field">{t("create.fieldDescription")}<textarea value={description} placeholder={t("create.placeholderDescription")} onChange={e=>setDescription(e.target.value)}/></label>
      <label className="field">{t("sla.category")}<input value={category} onChange={e=>setCategory(e.target.value)}/></label>
      <Select required label={t("create.fieldPriority")} value={priority} options={TICKET_PRIORITIES.map(value=>[value,t("priority."+value)])}
        onChange={value=>setPriority(value as TicketPriority)}/>
      <div className="field">{t("col.assignee")}<UserPicker value={assignedToUserId} onChange={assign}/></div>
      <div className="actions end"><Button variant="outline" onClick={close}>{t("create.cancel")}</Button>
        <Button type="submit" disabled={action.pending || !title.trim()}>{t(action.pending?"create.opening":"create.submit")}</Button></div>
    </form>
  </Modal>;
}
export function TicketsPage() {
  const {t} = useTranslation("tickets");
  const can = useAccess();
  const [params,setParams] = useSearchParams();
  const [open,setOpen] = useState(false);
  const {filters,change,reset,page,setPage} = useFilters<SearchTicketsParams>({sortBy:"priority",sortDir:"desc"});
  const search = useDebounced(filters.search);
  const query = {...filters,pageNumber:page,pageSize:20,search};
  const rows = useData(["tickets","list",query],()=>searchTickets(query));
  const newTicket = can("Tickets.Create");
  return <>
    <EntityPageHeader icon={Ticket} title={t("list.title")} description={t("list.description")} unit="ticket" total={rows.data?.totalCount}>
      {newTicket && <Button onClick={()=>setOpen(true)}><Plus/>{t("list.new")}</Button>}
    </EntityPageHeader>
    <SlaMetricsPanel/><PolicyManager/>
    <div className="panel stack">
      <div className="filters">
        <EntitySearch value={filters.search ?? ""} onChange={search=>change({search})} placeholder={t("list.searchPlaceholder")}/>
        <Select label={t("filter.status")} options={TICKET_STATUSES.map(key=>[key,t("status."+key)])} value={filters.status}
          onChange={status=>change({status:(status || null) as TicketStatus|null})}/>
        <Select label={t("filter.priority")} options={TICKET_PRIORITIES.map(key=>[key,t("priority."+key)])} value={filters.priority}
          onChange={priority=>change({priority:(priority || null) as TicketPriority|null})}/>
      </div>
      <div className="filters">
        <div className="field">{t("col.assignee")}<UserPicker value={filters.assignedToUserId ?? null} onChange={assignedToUserId=>change({assignedToUserId})}/></div>
        <div className="field">{t("detail.properties.reporter")}<UserPicker value={filters.reporterUserId ?? null} onChange={reporterUserId=>change({reporterUserId})}/></div>
        <label className="row"><input type="checkbox" checked={!!filters.overdueOnly} onChange={e=>change({overdueOnly:e.target.checked})}/>{t("sla.overdue")}</label>
        <Button variant="ghost" onClick={reset}>{t("empty.clearFilters")}</Button>
      </div>
      <div className="actions">{["priority","status","updated"].map(key=>{
        const sortBy = key==="updated" ? "updatedAtUtc":key;
        return <Button size="sm" variant={filters.sortBy===sortBy ? "soft":"ghost"} key={key}
          onClick={()=>change({sortBy,sortDir:filters.sortBy===sortBy && filters.sortDir==="desc" ? "asc":"desc"})}>
          {t("col."+key)} {filters.sortBy===sortBy && (filters.sortDir==="asc" ? "↑":"↓")}</Button>;
      })}</div>
    </div>
    <Result query={rows}>{data=><>
      {data.items.length ? <Table headers={["subject","priority","status","assignee","updated"].map(key=>t("col."+key))}>
        {data.items.map(row=><tr key={row.id}>
          <td><Link to={"/tickets/"+id(row.id)} aria-label={t("aria.openTicket",{title:row.title})}><bdi>{row.number}</bdi>{" · "}<bdi>{row.title}</bdi></Link></td>
          <td><EntityStatusBadge tone={PRIORITY_TONE[row.priority]}>{t("priority."+row.priority)}</EntityStatusBadge></td>
          <td><EntityStatusBadge tone={STATUS_TONE[row.status]}>{t("status."+row.status)}</EntityStatusBadge></td>
          <td><bdi>{row.assignedToUserId || t("row.unassigned")}</bdi></td>
          <td><bdi>{formatDateTimeMono(row.updatedAtUtc || row.createdAtUtc)}</bdi></td></tr>)}
      </Table> : <Empty title={t(search?"empty.searchTitle":"empty.title")} body={t(search?"empty.searchBodyTerm":"empty.body",{term:search})}/>}
      <Pager page={page} total={data.totalCount} change={setPage}/>
    </>}</Result>
    {newTicket && (open || params.has("create")) && <NewTicket close={()=>{setOpen(false);if(params.has("create")) setParams({},{replace:true});}}/>}
  </>;
}
