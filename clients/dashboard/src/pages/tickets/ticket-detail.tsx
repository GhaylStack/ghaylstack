import {useState} from "react";
import {useParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {getTicketById,assignTicket,reopenTicket,resolveTicket,listTicketComments,addTicketComment,type TicketDto} from "@/api/tickets";
import {useAuth,useAccess} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {formatTimestamp} from "@/lib/list-helpers";
import {PRIORITY_TONE,STATUS_TONE} from "@/lib/ticket-enums";
import {EntityDetailBack,EntityStatusBadge} from "@/components/list";
import {UserPicker} from "@/components/identity/user-picker";
import {Button} from "@/components/ui/button";
import {Empty,Modal,Panel,Result} from "@/components/shared";
import {TicketSlaDetail} from "./sla";
function Ticket({ticket}:{ticket:TicketDto}) {
  const {t} = useTranslation("tickets");
  const {user} = useAuth();
  const can = useAccess();
  const comments = useData(["tickets","comments",ticket.id],()=>listTicketComments(ticket.id));
  const action = useAction("tickets");
  const [modal,show] = useState<"assign"|"resolve">();
  const [picked,setPicked] = useState(false);
  const [assignee,select] = useState<string|null>(ticket.assignedToUserId ?? null);
  const [note,setNote] = useState("");
  const [reply,setReply] = useState("");
  const closed = ticket.status==="Resolved" || ticket.status==="Closed";
  const assign = can("Tickets.Assign");
  return <>
    <header className="page-heading">
      <div><small><bdi>{ticket.number}</bdi></small><h1 dir="auto">{ticket.title}</h1></div>
      {<div className="actions">
        {closed ? can("Tickets.Reopen") && <Button disabled={action.pending} onClick={()=>void action.run(()=>reopenTicket(ticket.id),()=>toast.success(t("detail.hero.toastReopened")))}>{t("detail.hero.reopen")}</Button> :
          <>{assign && <Button variant="outline" onClick={()=>{select(ticket.assignedToUserId ?? null);setPicked(false);show("assign");}}>{t(ticket.assignedToUserId ? "detail.hero.reassign":"detail.hero.assign")}</Button>}
          {can("Tickets.Resolve") && <Button onClick={()=>show("resolve")}>{t("detail.hero.resolve")}</Button>}</>}
      </div>}
    </header>
    <div className="columns">
      <Panel title={t("detail.description.title")}>
        <p className="prose" dir="auto">{ticket.description || t("detail.description.empty")}</p>
        {ticket.resolutionNote && <><h3>{t("detail.description.resolution")}</h3><p dir="auto">{ticket.resolutionNote}</p></>}
      </Panel>
      <Panel title={t("detail.properties.title")}>
        <div className="actions">
          <EntityStatusBadge tone={STATUS_TONE[ticket.status]}>{t("status."+ticket.status)}</EntityStatusBadge>
          <EntityStatusBadge tone={PRIORITY_TONE[ticket.priority]}>{t("priority."+ticket.priority)}</EntityStatusBadge>
        </div>
        <dl className="facts">
          <dt>{t("detail.properties.assignee")}</dt><dd><bdi>{ticket.assignedToUserId || t("detail.unassigned")}</bdi></dd>
          <dt>{t("detail.properties.reporter")}</dt><dd><bdi>{ticket.reporterUserId}</bdi></dd>
          <dt>{t("detail.properties.created")}</dt><dd><bdi>{formatTimestamp(ticket.createdAtUtc)}</bdi></dd>
          <dt>{t("detail.properties.updated")}</dt><dd><bdi>{formatTimestamp(ticket.updatedAtUtc)}</bdi></dd>
        </dl>
      </Panel>
    </div>
    <TicketSlaDetail ticket={ticket}/>
    <Panel title={t("detail.comments.title")}>
      <Result query={comments}>{rows=>rows.length ? rows.map(row=><article key={row.id}>
        <div className="apart"><strong><bdi>{user?.id===row.authorUserId?t("detail.comments.self"):row.authorUserId}</bdi></strong>
          <small><bdi>{formatTimestamp(row.createdAtUtc)}</bdi></small></div><p dir="auto" className="prose">{row.body}</p>
      </article>) : <Empty title={t("detail.comments.none")} body={t("detail.comments.empty")}/>}</Result>
      {can("Tickets.Comment") && <form className="stack" onSubmit={event=>{
        event.preventDefault();
        if(!closed && reply.trim()) void action.run(()=>addTicketComment(ticket.id,reply.trim()),()=>{
          setReply("");toast.success(t("detail.comments.toastPosted"));
        });
      }}>
        <textarea required aria-label={t("detail.comments.ariaAdd")} value={reply} disabled={closed} maxLength={8192}
          placeholder={t(closed?"detail.comments.placeholderDisabled":"detail.comments.placeholder")} onChange={e=>setReply(e.target.value)}/>
        <div className="apart"><small>{t("detail.comments.charCount",{count:reply.length})}</small>
          <Button type="submit" disabled={action.pending || closed || !reply.trim()}>{t("detail.comments.post")}</Button></div>
      </form>}
    </Panel>
    {modal==="assign" && assign && !closed && <Modal open title={t("detail.hero.assign")} close={()=>show(undefined)} locked={action.pending}>
      <UserPicker value={assignee} disabled={action.pending} onChange={value=>{setPicked(true);select(value);}}/><small>{t("detail.assign.hintAssignee")}</small>
      <Button disabled={action.pending || !picked} onClick={()=>void action.run(()=>assignTicket(ticket.id,assignee),()=>{
        show(undefined);toast.success(t(assignee?"detail.assign.toastAssigned":"detail.assign.toastUnassigned"));
      })}>{t("detail.assign.submit")}</Button>
    </Modal>}
    {modal==="resolve" && !closed && can("Tickets.Resolve") && <Modal open title={t("detail.hero.resolve")} close={()=>show(undefined)} locked={action.pending} description={t("detail.resolve.desc")}>
      <label className="field">{t("detail.resolve.fieldNote")}<textarea value={note} placeholder={t("detail.resolve.placeholder")} onChange={e=>setNote(e.target.value)}/></label>
      <Button disabled={action.pending} onClick={()=>void action.run(()=>resolveTicket(ticket.id,note.trim() || null),()=>{
        setNote("");show(undefined);toast.success(t("detail.resolve.toast"));
      })}>{t("detail.resolve.submit")}</Button>
    </Modal>}
  </>;
}
export function TicketDetailPage() {
  const {ticketId=""} = useParams();
  const {t} = useTranslation("tickets");
  const query = useData(["tickets","detail",ticketId],()=>getTicketById(ticketId),!!ticketId);
  return <>
    <div className="apart"><EntityDetailBack to="/tickets" label={t("detail.back")}/>
      <Button variant="ghost" onClick={()=>void query.refetch()}>{t("detail.hero.refresh")}</Button></div>
    <Result query={query} missing={<Empty title={t("detail.notFound.title")} body={t("detail.notFound.body")}/>}>
      {ticket=><Ticket key={ticket.id} ticket={ticket}/>}</Result>
  </>;
}
