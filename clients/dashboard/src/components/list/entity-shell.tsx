import * as React from "react";
import type { LucideIcon } from "lucide-react";
import { type ToneIconTileTone } from "./tone-icon-tile";
export type EntityUnit = "brand" | "category" | "event" | "file" | "group" | "invoice" | "item" | "role" | "session" | "ticket" | "user";
export type EntityStatusTone = "default" | "success" | "warning" | "danger" | "info";

import { ChevronLeft,ChevronRight,Search } from "lucide-react";
import {useTranslation} from "react-i18next";
import {cn} from "@/lib/cn";
import {ToneIconTile} from "./tone-icon-tile";
import {Skeleton} from "../ui/skeleton";
import {Avatar} from "../ui/avatar";
export const EntityMobileCard = React.forwardRef<HTMLAnchorElement,React.AnchorHTMLAttributes<HTMLAnchorElement> & {dim?:boolean}>(
  function EntityMobileCard({dim,className,...props},ref) {
    return <a ref={ref} {...props} className={cn("record",dim && "muted",className)}>{props.children}</a>;
  });
export function EntityPageHeader({ icon, title, tone, total, unit, description, children, }: {
    icon: LucideIcon;
    title: React.ReactNode;
    tone?: ToneIconTileTone;
    total?: number | null;
    unit?: EntityUnit;
    description?: React.ReactNode;
    children?: React.ReactNode;
}): React.JSX.Element {
  const {t} = useTranslation();
  return <header className="page-heading">
    <div className="row"><ToneIconTile icon={icon} tone={tone} size="lg"/><div>
    <h1>{title} {total != null && <small>{t("unit."+(unit ?? "item"),{count:total})}</small>}</h1>
    {description && <p>{description}</p>}</div></div>
    <div className="actions">{children}</div></header>;
}

export function EntitySearch({ value, onChange, placeholder, autoFocus, }: {
    value: string;
    onChange: (next: string) => void;
    placeholder?: string;
    autoFocus?: boolean;
}): React.JSX.Element {
  const {t} = useTranslation();
  const text = placeholder ?? t("search");
  const field = React.useRef<HTMLInputElement>(null);
  React.useEffect(() => {if(autoFocus) field.current?.focus();},[autoFocus]);
  return <div className="search"><Search aria-hidden="true"/><input type="search" ref={field}
    placeholder={text} value={value} aria-label={text} onChange={e=>onChange(e.target.value)}/></div>;
}

export function EntityPager({ page, totalPages, hasPrev, hasNext, onPrev, onNext, }: {
    page: number;
    totalPages: number;
    hasPrev: boolean;
    hasNext: boolean;
    onPrev: () => void;
    onNext: () => void;
}): React.JSX.Element | null {
  const {t} = useTranslation();
  if (!hasPrev && !hasNext && totalPages<=1) return null;
  return <nav className="pager">
    <button type="button" className="icon" disabled={!hasPrev} onClick={onPrev} aria-label={t("list.prevPage")}><ChevronLeft className="mirror"/></button>
    <span aria-live="polite">{t("list.pageOf",{page,total:Math.max(totalPages,page)})}</span>
    <button type="button" className="icon" disabled={!hasNext} onClick={onNext} aria-label={t("list.nextPage")}><ChevronRight className="mirror"/></button>
  </nav>;
}

export function EntityEmpty({ icon: Icon, title, body, action, }: {
    icon: LucideIcon;
    title: string;
    body?: React.ReactNode;
    action?: React.ReactNode;
}): React.JSX.Element {
  return <div className="empty" role="status"><Icon/><h2>{title}</h2>{body && <p>{body}</p>}{action}</div>;
}

export function EntityListCard({ className, children, ...rest }: {
    className?: string;
    children: React.ReactNode;
} & React.HTMLAttributes<HTMLDivElement>): React.JSX.Element {
  return <div className={cn("panel flush",className)} {...rest}>{children}</div>;
}

export function EntityListHeader({ className, children, }: {
    className: string;
    children: React.ReactNode;
}): React.JSX.Element {
  return <div className={cn("row list-head",className)}>{children}</div>;
}

export function EntityListRow({ className, isLast, dim, children, onClick, }: {
    className: string;
    isLast?: boolean;
    dim?: boolean;
    children: React.ReactNode;
    onClick?: () => void;
}): React.JSX.Element {
  const style = cn("record",isLast && "last",dim && "muted",className);
  return onClick ? <button type="button" className={style} onClick={onClick}>{children}</button> : <div className={style}>{children}</div>;
}

export function EntityInitialsAvatar({ name, size, className, }: {
    name: string;
    size?: number;
    className?: string;
}): React.JSX.Element {
  return <Avatar name={name} className={className} style={{width:size,height:size}}/>;
}

export function EntityStatusBadge({ tone, withDot, children, className, }: {
    tone?: EntityStatusTone;
    withDot?: boolean;
    children: React.ReactNode;
    className?: string;
}): React.JSX.Element {
  return <span className={cn("badge","tone-"+(tone ?? "default"),className)}>{withDot && <i className="dot"/>}{children}</span>;
}

export function EntityListLoading({ rows, desktopColumns, mobile, }: {
    rows?: number;
    desktopColumns: string;
    mobile?: boolean;
}): React.JSX.Element {
  const {t} = useTranslation();
  return <div className="stack" role="status" aria-label={t("list.loading")} data-mobile={mobile}>
    {Array.from({length:rows ?? 4},(_,i) => <Skeleton key={i} className={desktopColumns}/>)}</div>;
}
export function EntityFilterPill<T extends string|boolean|null>({label,value,onChange,options}:{
  label?:string; value:T; onChange:(next:T)=>void; options:ReadonlyArray<{value:T;label:string}>;
}) {
  const {t} = useTranslation();
  return <select aria-label={label ?? t("list.all")} value={options.findIndex(item => item.value===value)}
    onChange={event => onChange(options[Number(event.target.value)].value)}>
    {options.map((option,index) => <option key={index} value={index}>{option.label}</option>)}
  </select>;
}
