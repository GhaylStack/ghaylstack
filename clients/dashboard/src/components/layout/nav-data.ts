import type { ParseKeys } from "i18next";
export type NavSpec = {
    to: string;
    labelKey: ParseKeys<"common">;
    icon: React.ComponentType<{
        className?: string;
    }>;
    perm?: string;
    anyPerm?: readonly string[];
};
export type NavSection = {
    id: string;
    captionKey: ParseKeys<"common">;
    icon: React.ComponentType<{
        className?: string;
    }>;
    items: NavSpec[];
};

import {
  Activity,Boxes,Building2,ChartColumn,ClipboardList,CreditCard,FileBarChart,Files,FolderTree,
  Gauge,Headphones,Inbox,KeyRound,Layers,MessagesSquare,Monitor,Network,Package,Receipt,
  ScrollText,Settings,ShieldCheck,Tags,Ticket,Trash2,Users,UsersRound,Wallet,Workflow,
} from "lucide-react";
import {ALL_TRASH_PERMISSIONS} from "@/lib/trash-permissions";
import {workflowIcons} from "../workflow-icons";
const link = (to:string,key:string,icon:NavSpec["icon"],perm?:string):NavSpec =>
  ({to,labelKey:"nav."+key,icon,perm:perm && "Permissions."+perm});
export const topNavTop:NavSpec[] = [
  link("/","overview",Gauge),link("/activity","liveActivity",Activity),
  link("/chat","chat",MessagesSquare,"Chat.Channels.View"),link("/files","myFiles",Files,"Files.Upload"),
  link("/reports","reports",FileBarChart,"Reporting.View"),
];
export const topNavBottom:NavSpec[] = [link("/settings","settings",Settings)];
export const sections:NavSection[] = [
  {id:"operations",captionKey:"nav.section.operations",icon:ChartColumn,items:[
    link("/subscription","subscription",CreditCard,"Billing.View"),link("/wallet","wallet",Wallet,"Billing.View"),
    link("/invoices","invoices",Receipt,"Billing.View"),
  ]},
  {id:"organizations",captionKey:"nav.organizations",icon:Building2,items:[
    link("/organizations","structure",Network,"Organizations.View"),link("/organizations/types","unitTypes",Layers,"Organizations.View"),
  ]},
  {id:"workflows",captionKey:"nav.workflows",icon:Workflow,items:[
    link("/workflows/definitions","workflowDefinitions",workflowIcons.definitions,"Workflows.ManageDefinitions"),
    link("/workflows/requests","workflowRequests",Inbox,"Workflows.Request"),
    link("/workflows/tasks","workflowTasks",ClipboardList),link("/workflows/delegations","workflowDelegations",workflowIcons.delegations),
  ]},
  {id:"catalog",captionKey:"nav.section.catalog",icon:Boxes,items:[
    link("/catalog/brands","brands",Tags,"Catalog.Brands.View"),
    link("/catalog/categories","categories",FolderTree,"Catalog.Categories.View"),
    link("/catalog/products","products",Package,"Catalog.Products.View"),
  ]},
  {id:"helpdesk",captionKey:"nav.section.helpdesk",icon:Headphones,items:[
    link("/tickets","tickets",Ticket,"Tickets.View"),
  ]},
  {id:"identity",captionKey:"nav.section.identity",icon:ShieldCheck,items:[
    link("/identity/users","users",Users,"Users.Update"),link("/identity/roles","roles",KeyRound,"Roles.Update"),
    link("/identity/groups","groups",UsersRound,"Groups.Update"),
  ]},
  {id:"system",captionKey:"nav.section.system",icon:Monitor,items:[
    link("/system/audits","audits",ScrollText,"AuditTrails.View"),
    link("/system/sessions","sessions",Monitor,"Sessions.ViewAll"),
    {...link("/system/trash","trash",Trash2),anyPerm:ALL_TRASH_PERMISSIONS},
    link("/system/health","health",Activity),
  ]},
];
export function visibleItems(items:NavSpec[],permissions:readonly string[]) {
  return items.filter(item=>(!item.perm || permissions.includes(item.perm)) &&
    (!item.anyPerm || item.anyPerm.some(perm=>permissions.includes(perm))));
}
export function visibleSections(permissions:readonly string[]) {
  return sections.map(section=>({...section,items:visibleItems(section.items,permissions)})).filter(section=>section.items.length>0);
}
export function findSectionForPath(pathname:string) {
  return sections.find(section=>section.items.some(item=>pathname===item.to || pathname.startsWith(item.to+"/")))?.id ?? null;
}
export function navigation(permissions:readonly string[]) {
  return [...visibleItems(topNavTop,permissions), ...visibleSections(permissions).flatMap(section=>section.items),
    ...visibleItems(topNavBottom,permissions)];
}
