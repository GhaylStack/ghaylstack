import {useId,useRef,type ReactNode} from "react";
import {useTranslation} from "react-i18next";
import {Inbox,LoaderCircle,RefreshCw,ShieldAlert} from "lucide-react";
import {type UseQueryResult} from "@tanstack/react-query";
import {ApiRequestError} from "@/lib/api-client";
import {describe} from "@/lib/list-helpers";
import {EntityEmpty,EntityPager,ErrorBand} from "./list";
import {Dialog,DialogContent,DialogTitle,DialogDescription,DialogFooter,SheetContent} from "./ui/dialog";
import {Button} from "./ui/button";

export function Busy({text}:{text?:string}) {
  const {t} = useTranslation();
  return <div role="status" className="busy"><LoaderCircle className="spin"/>{text ?? t("list.loading")}</div>;
}
export function Denied() {
  const {i18n} = useTranslation();
  const title = i18n.language==="ar-OM" ? "لا تملك صلاحية الوصول إلى هذه الصفحة." : "You do not have access to this page.";
  return <div role="alert"><EntityEmpty icon={ShieldAlert} title={title} body={<bdi>{403}</bdi>}/></div>;
}
export function Empty({title,body,action}:{title?:string;body?:ReactNode;action?:ReactNode}) {
  const {t} = useTranslation();
  return <EntityEmpty icon={Inbox} title={title || t("list.noMatches")} body={body} action={action}/>;
}
export function Result<T>({query,missing,children}:{query:UseQueryResult<T,Error>;missing?:ReactNode;children:(data:T)=>ReactNode}) {
  const {t} = useTranslation();
  if (query.isPending) return <Busy/>;
  if(query.isError) {
    if(query.error instanceof ApiRequestError) {
      if(query.error.status===403) return <Denied/>;
      if(query.error.status===404 && missing) return <>{missing}</>;
    }
    return <div className="stack"><ErrorBand message={describe(query.error)}/>
      <Button variant="outline" onClick={() => void query.refetch()}><RefreshCw/>{t("routeError.reload")}</Button></div>;
  }
  if (query.data==null && missing) return <>{missing}</>;
  return <>{children(query.data)}</>;
}
export function Modal({open,close,title,description,children,locked=false,sheet=false,className}:{
  open:boolean;close:()=>void;title:ReactNode;description?:ReactNode;children:ReactNode;locked?:boolean;sheet?:boolean;className?:string;
}) {
  const previous = useRef<HTMLElement|null>(null);
  const Content = sheet ? SheetContent : DialogContent;
  return <Dialog open={open} onOpenChange={next=>{if (!next && !locked) close();}}>
    <Content className={className} showClose={!locked} {...(description ? {} : {"aria-describedby":undefined})}
      onOpenAutoFocus={() => {previous.current = document.activeElement as HTMLElement|null;}}
      onCloseAutoFocus={e => {
        if (previous.current?.isConnected && previous.current !== document.body) {e.preventDefault();previous.current.focus();}
      }}
      onEscapeKeyDown={e => { if(locked) e.preventDefault(); }}
      onPointerDownOutside={e => { if(locked) e.preventDefault(); }}>
      <DialogTitle>{title}</DialogTitle>
      {description && <DialogDescription>{description}</DialogDescription>}
      {children}
    </Content>
  </Dialog>;
}
export function Confirm({title,children,label,close,act,pending}:{
  title:string;children?:ReactNode;label?:string;close:()=>void;act:()=>void;pending?:boolean;
}) {
  const {t} = useTranslation();
  return <Modal open title={title} close={close} locked={pending}>
    {children}<DialogFooter><Button disabled={pending} variant="outline" onClick={close}>{t("signOut.cancel")}</Button>
    <Button disabled={pending} variant="destructive" onClick={act}>{label ?? title}</Button></DialogFooter>
  </Modal>;
}
export function Pager({page,total,size=20,totalPages,change}:{page:number;total:number;size?:number;totalPages?:number;change:(n:number)=>void}) {
  const pages = totalPages ?? Math.ceil(total/size);
  return <EntityPager page={page} totalPages={pages} hasPrev={page > 1} hasNext={page < pages}
    onPrev={()=>change(page-1)} onNext={()=>change(page+1)}/>;
}
export function Table({headers,children}:{headers:string[];children:ReactNode}) {
  return <div className="table-wrap" role="region" aria-label={headers[0]}>
    <table><thead><tr>{headers.map((label,index)=><th key={index} scope="col">{label}</th>)}</tr></thead>
      <tbody>{children}</tbody></table></div>;
}
export function Panel({title,action,body,children}:{title:ReactNode;action?:ReactNode;body?:ReactNode;children:ReactNode}) {
  const heading = useId();
  return <section className="panel stack" aria-labelledby={heading}><div className="section-heading">
    <div><h2 id={heading}>{title}</h2>{body && <p>{body}</p>}</div>{action}</div>{children}</section>;
}
export function Select({label,value,onChange,options,required,all,disabled}:{
  label:string;value?:string|null;onChange:(value:string)=>void;options:readonly (readonly [string,string])[];
  required?:boolean;all?:string;disabled?:boolean;
}) {
  const {t} = useTranslation();
  return <label className="field">{label}
    <select aria-label={label} value={value ?? ""} onChange={event => onChange(event.target.value)} required={required} disabled={disabled}>
      <option value="">{all || (required ? t("list.selectLabel",{label}) : t("list.all"))}</option>
      {options.map(([key,name])=><option key={key} value={key}>{name}</option>)}
    </select></label>;
}
