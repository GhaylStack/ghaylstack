import * as React from "react";
import type { LucideIcon } from "lucide-react";
export type EntityDetailStatTone = "default" | "success" | "primary" | "warning" | "danger";

import {Link} from "react-router-dom";
import {ArrowLeft} from "lucide-react";
import {cn} from "@/lib/cn";
import {Avatar} from "../ui/avatar";
export function EntityDetailBack({ to, label, }: {
    to: string;
    label: string;
}): React.JSX.Element {
  return <Link className="back" to={to}><ArrowLeft className="mirror"/>{label}</Link>;
}

export function EntityDetailHero({ avatar, title, badges, subtitle, actions, stats, meta, className, }: {
    avatar?: React.ReactNode;
    title: React.ReactNode;
    badges?: React.ReactNode;
    subtitle?: React.ReactNode;
    actions?: React.ReactNode;
    stats?: React.ReactNode;
    meta?: React.ReactNode;
    className?: string;
}): React.JSX.Element {
  return <header className={cn("hero stack",className)}>
    <div className="page-heading"><div className="row">{avatar}<div>
      <h1>{title}</h1>{badges}{subtitle && <p>{subtitle}</p>}</div></div>
      <div className="actions">{actions}</div></div>{stats}{meta}
  </header>;
}

export function EntityDetailAvatar({ name, src, icon: Icon, className, }: {
    name?: string;
    src?: string | null;
    icon?: LucideIcon;
    className?: string;
}): React.JSX.Element {
  return Icon && !src ? <span className={cn("tile",className)}><Icon/></span> : <Avatar name={name} src={src} size="lg" className={className}/>;
}

export function EntityDetailStat({ icon: Icon, value, label, tone, }: {
    icon?: LucideIcon;
    value: React.ReactNode;
    label: string;
    tone?: EntityDetailStatTone;
}): React.JSX.Element {
  return <div className={cn("metric","tone-"+(tone ?? "default"))}>
    <span>{Icon && <Icon/>}{label}</span><strong>{value}</strong></div>;
}

export function EntityDetailMeta({ icon: Icon, children, hideOnMobile, hideOnTablet, }: {
    icon?: LucideIcon;
    children: React.ReactNode;
    hideOnMobile?: boolean;
    hideOnTablet?: boolean;
}): React.JSX.Element {
  return <span className={cn("row",hideOnMobile && "desktop",hideOnTablet && "wide")}>{Icon && <Icon/>}{children}</span>;
}

export function EntityDetailSection({ title, icon: Icon, description, action, footer, padded, className, children, }: {
    title?: React.ReactNode;
    icon?: LucideIcon;
    description?: React.ReactNode;
    action?: React.ReactNode;
    footer?: React.ReactNode;
    padded?: boolean;
    className?: string;
    children: React.ReactNode;
}): React.JSX.Element {
  return <section className={cn("panel stack",padded === false && "flush",className)}>
    {(title || action) && <div className="section-heading">
      <div><h2>{Icon && <Icon/>}{title}</h2>{description && <p>{description}</p>}</div>{action}</div>}
    {children}{footer && <footer>{footer}</footer>}
  </section>;
}
