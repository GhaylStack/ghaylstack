import {useState,useEffect} from "react";
import {Link,useNavigate,useParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {type Definition,type RequestRow,type Grant,type Details,type Action} from "@/api/workflows";
import {getFileMetadata} from "@/api/files";
import {id as encode} from "@/api/http";
import {useAccess,useAuth} from "@/auth/use-auth";
import {useAction,useData} from "@/hooks/data";
import {downloadFile} from "@/lib/file-links";
import {formatTimestamp} from "@/lib/list-helpers";
import {workflowIcons} from "@/components/workflow-icons";
import {FileDropzone} from "@/components/file/file-dropzone";
import {EntityPageHeader,EntityDetailBack} from "@/components/list";
import {Empty,Modal,Panel,Result,Confirm,Table} from "@/components/shared";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
import {Choice,GrantForm,PathEditor} from "./forms";
import {useWorkflow,useWorkflowWrite} from "./hooks";

function Definitions(){
  const {t}=useTranslation("workflows");
  const definitions=useWorkflow<Definition[]>("definitions");
  const [editing,edit]=useState<Definition|null>();
  const write=useWorkflowWrite();
  return <>
    <EntityPageHeader title={t("definitions")} icon={workflowIcons.definitions}>
      <Button onClick={()=>edit(null)}>{t("newPath")}</Button>
    </EntityPageHeader>
    <Result query={definitions}>{rows=>rows.length ? rows.map(row=>
      <Panel key={row.id} title={row.name} body={t("version")+" "+row.version}
        action={row.active && <Badge variant="success">{t("active")}</Badge>}>
        <ol className="stack">{row.steps.map((step,index)=><li key={index}>{index+1}{" · "}<strong>{step.name}</strong>
          {" · "}{t(step.assigneeKind)} <bdi>{step.targetId}</bdi></li>)}</ol>
        <div className="actions">
          <Button variant="outline" onClick={()=>edit(row)}>{t("newVersion")}</Button>
          {!row.active && <Button disabled={write.isPending} onClick={()=>write.mutate({path:"definitions/activate",body:{id:row.id}})}>{t("activate")}</Button>}
        </div>
      </Panel>):<Empty title={t("empty")}/>}</Result>
    {editing!==undefined && <PathEditor initial={editing || undefined} close={()=>edit(undefined)}/>}
  </>;
}

function NewRequest({close}:{close:()=>void}){
  const {t}=useTranslation("workflows");
  const navigate=useNavigate();
  const [subject,type]=useState("");
  const [versionId,pick]=useState("");
  const definitions=useWorkflow<Definition[]>("definitions");
  const write=useWorkflowWrite();
  const options=definitions.data?.filter(row=>row.active) ?? [];
  const valid=options.some(item=>item.id===versionId) && subject.trim();
  return <Modal open title={t("newRequest")} close={close} locked={write.isPending}>
    <form className="stack" onSubmit={event=>{
      event.preventDefault();if(!valid || write.isPending)return;
      write.mutate({path:"requests",body:{versionId,subject:subject.trim()}},{onSuccess:key=>{
        close();void navigate("/workflows/requests/"+encode(key));
      }});
    }}>
      <Result query={definitions}>{()=>options.length ? <Choice label={t("definitions")} value={versionId} change={pick}
        options={options.map(row=>({id:row.id,name:row.name+" · "+t("version")+" "+row.version}))}/> :
        <Empty title={t("empty")}/>}</Result>
      <label className="field">{t("subject")}<input required value={subject} onChange={e=>type(e.target.value)}/></label>
      <Button type="submit" disabled={!valid || write.isPending}>{t("create")}</Button>
    </form>
  </Modal>;
}
function Requests({tasks}:{tasks:boolean}){
  const {t}=useTranslation("workflows");
  const [creating,open]=useState(false);
  const section=tasks?"tasks":"requests";
  const list=useWorkflow<RequestRow[]>(section);
  return <>
    <EntityPageHeader title={t(section)} icon={workflowIcons[section]}>
      {!tasks && <Button onClick={()=>open(true)}>{t("newRequest")}</Button>}
    </EntityPageHeader>
    <Result query={list}>{rows=>rows.length ? <Table headers={[t("subject"),t("step"),t("version"),t("details")]}>
      {rows.map(row=><tr key={row.id}>
        <td><Link to={"/workflows/"+section+"/"+encode(row.id)}><bdi>{row.subject}</bdi></Link></td>
        <td>{row.step}</td><td>{row.revision}</td><td><Badge>{t(row.status)}</Badge></td>
      </tr>)}</Table> : <Empty title={t("empty")}/>}</Result>
    {creating && <NewRequest close={()=>open(false)}/>}
  </>;
}

function FileAttachment({fileId}:{fileId:string}){
  const {t}=useTranslation("files");
  const data=useData(["files","metadata",fileId],()=>getFileMetadata(fileId));
  const link=useAction();
  return <Result query={data}>{file=><div className="apart"><bdi>{file.originalFileName}</bdi>
    <Button variant="outline" disabled={link.pending} onClick={()=>void link.run(()=>downloadFile(fileId,file.originalFileName))}>{t("preview.download")}</Button>
  </div>}</Result>;
}
function DetailsView({value}:{value:Details}){
  const {t}=useTranslation("workflows");
  const {user}=useAuth();
  const can=useAccess();
  const write=useWorkflowWrite();
  const [comment,type]=useState("");
  const row=value.request;
  const editable=value.canEdit && (row.status==="Draft" || row.status==="Returned");
  const actions:Action[]=[];
  if(editable)actions.push("Submit");
  if(value.canDecide)actions.push("Approve","Return","Reject");
  if(value.canEdit && user?.id===row.requesterId && (editable || row.status==="Pending")) actions.push("Cancel");
  function decide(action:Action) {
    if(write.isPending || !actions.includes(action))return;
    write.mutate({path:"requests/act",body:{id:row.id,expectedRevision:row.revision,action,comment:comment.trim()}},
      {onSuccess:()=>type("")});
  }
  return <>
    <Panel title={row.subject} body={value.definition.name} action={<Badge>{t(row.status)}</Badge>}>
      <dl className="facts">
        <dt>{t("version")}</dt><dd>{row.revision}</dd>
        <dt>{t("step")}</dt><dd>{row.step}{" · "}{value.definition.steps[row.step]?.name ?? value.definition.steps[row.step-1]?.name}</dd>
        <dt>{t("unit")}</dt><dd><bdi>{row.unitId}</bdi></dd>
        {row.sourceType && <><dt>{t("source")}</dt><dd><bdi>{row.sourceType} {row.sourceId}</bdi></dd></>}
      </dl>
      {actions.length>0 && <>
        <label className="field">{t("comment")}<textarea maxLength={2000} disabled={write.isPending} value={comment} onChange={e=>type(e.target.value)}/></label>
        <div className="actions">{actions.map(action=><Button key={action} disabled={write.isPending}
          variant={action==="Reject" || action==="Cancel"?"destructive":action==="Return"?"outline":"default"}
          onClick={()=>decide(action)}>{t(action)}</Button>)}</div>
      </>}
    </Panel>
    <Panel title={t("attachments")}>
      {value.attachments.map(fileId=><FileAttachment key={fileId} fileId={fileId}/>)}
      {editable && can("Workflows.Request") && can("Files.Upload") && <FileDropzone disabled={write.isPending}
        options={{ownerType:"WorkflowRequest",ownerId:row.id,category:"Document",visibility:"Private",maxBytes:50*1024**2}}
        onUploaded={file=>write.mutate({path:"requests/attachments",body:{id:row.id,fileId:file.id}})}/>}
      {!value.attachments.length && !editable && <Empty title={t("empty")}/>}
    </Panel>
    <Panel title={t("history")}>
      {value.history.map((item,index)=><article className="record vertical" key={index}>
        <div className="apart"><strong>{t(item.action)}{" · "}{t(item.status)}</strong><small><bdi>{formatTimestamp(item.at)}</bdi></small></div>
        <small>{t("version")} {item.revision}{" · "}{t("step")} {item.step}{" · "}{t("actor")} <bdi>{item.actorId}</bdi></small>
        {item.grantorId && <small>{t("grantor")} <bdi>{item.grantorId}</bdi></small>}
        {item.comment && <p className="prose" dir="auto">{item.comment}</p>}
      </article>)}
    </Panel>
  </>;
}
function RequestDetail({id,tasks}:{id:string;tasks:boolean}){
  const {t}=useTranslation("workflows");
  const detail=useWorkflow<Details>("requests/"+encode(id));
  const can=useAccess();
  const back=tasks || !can("Workflows.Request") ? "tasks":"requests";
  return <>
    <EntityDetailBack label={t(back)} to={"/workflows/"+back}/>
    <Result query={detail}>{value=><DetailsView value={value} key={value.request.id+"-"+value.request.revision}/>}</Result>
  </>;
}

function Delegations(){
  const {t}=useTranslation("workflows");
  const {user}=useAuth();
  const can=useAccess();
  const [creating,open]=useState(false);
  const [target,select]=useState<Grant>();
  const [now,update]=useState(Date.now);
  useEffect(()=>{const timer=setInterval(()=>update(Date.now()),30000);return ()=>clearInterval(timer);},[]);
  const list=useWorkflow<Grant[]>("delegations");
  const write=useWorkflowWrite();
  const state=(row:Grant)=>row.revokedAt?"revoked":Date.parse(row.endsAt)<=now?"expired":Date.parse(row.startsAt)>now?"scheduled":"active";
  return <>
    <EntityPageHeader icon={workflowIcons.delegations} title={t("delegations")}>
      {can("Workflows.Delegate") && <Button onClick={()=>open(true)}>{t("grant")}</Button>}
    </EntityPageHeader>
    <Result query={list}>{rows=>rows.length ? rows.map(row=><Panel key={row.id} title={<>{t("scopeApprove")}{" "}
      <Badge variant={state(row)==="active"?"success":"default"}>{t(state(row))}</Badge></>}>
      <dl className="facts">
        <dt>{t("grantor")}</dt><dd><bdi>{row.grantorId}</bdi></dd>
        <dt>{t("delegate")}</dt><dd><bdi>{row.delegateId}</bdi></dd>
        <dt>{t("unit")}</dt><dd><bdi>{row.unitId}</bdi></dd>
        <dt>{t("start")}</dt><dd><bdi>{formatTimestamp(row.startsAt)}</bdi></dd>
        <dt>{t("end")}</dt><dd><bdi>{formatTimestamp(row.endsAt)}</bdi></dd>
        {row.revokedAt && <><dt>{t("revoked")}</dt><dd><bdi>{formatTimestamp(row.revokedAt)}</bdi></dd></>}
      </dl>
      {can("Workflows.Delegate") && !row.revokedAt && row.grantorId===user?.id && <div><Button variant="outline" onClick={()=>select(row)}>{t("revoke")}</Button></div>}
    </Panel>):<Empty title={t("empty")}/>}</Result>
    {creating && <GrantForm close={()=>open(false)}/>}
    {target && can("Workflows.Delegate") && <Confirm title={t("revoke")} pending={write.isPending} close={()=>select(undefined)}
      act={()=>write.mutate({path:"delegations/revoke",body:{id:target.id}},{onSuccess:()=>select(undefined)})}>
      <bdi>{target.delegateId}</bdi><span>{formatTimestamp(target.endsAt)}</span></Confirm>}
  </>;
}
export function WorkflowsPage(){
  const {section,id}=useParams();
  const {t}=useTranslation("workflows");
  const can=useAccess();
  if(id && (section==="requests" || section==="tasks")) return <RequestDetail id={id} tasks={section==="tasks"}/>;
  if(section==="definitions" && can("Workflows.ManageDefinitions"))return <Definitions/>;
  if(section==="requests" && can("Workflows.Request"))return <Requests tasks={false}/>;
  if(section==="tasks")return <Requests tasks/>;
  if(section==="delegations")return <Delegations/>;
  return <div role="alert" className="notice error">{t("forbidden")}</div>;
}
