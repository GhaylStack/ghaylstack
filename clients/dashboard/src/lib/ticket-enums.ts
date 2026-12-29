import type {TicketStatus,TicketPriority} from "@/api/tickets";
import type {EntityStatusTone} from "@/components/list";
export const STATUS_TONE:Record<TicketStatus,EntityStatusTone> = {Open:"info",InProgress:"warning",Resolved:"success",Closed:"default"};
export const PRIORITY_TONE:Record<TicketPriority,EntityStatusTone> = {Low:"default",Medium:"info",High:"warning",Critical:"danger"};
export const STATUS_LABEL_KEY = {Open:"status.Open",InProgress:"status.InProgress",Resolved:"status.Resolved",Closed:"status.Closed"} as const;
export const PRIORITY_LABEL_KEY = {Low:"priority.Low",Medium:"priority.Medium",High:"priority.High",Critical:"priority.Critical"} as const;
