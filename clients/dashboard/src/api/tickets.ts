import type { PagedResponse } from "@/api/catalog";
export type TicketStatus = "Open" | "InProgress" | "Resolved" | "Closed";
export type TicketPriority = "Low" | "Medium" | "High" | "Critical";
export type TicketDto = {
    id: string;
    number: string;
    title: string;
    description?: string | null;
    status: TicketStatus;
    priority: TicketPriority;
    reporterUserId: string;
    assignedToUserId?: string | null;
    resolutionNote?: string | null;
    createdAtUtc: string;
    updatedAtUtc?: string | null;
    resolvedAtUtc?: string | null;
    closedAtUtc?: string | null;
    category?: string | null;
    sla?: {
        policyId: string;
        version: number;
        unitId: string;
        targets: SlaTarget[];
    } | null;
    commentCount: number;
    deletedOnUtc?: string | null;
    deletedBy?: string | null;
};
export type TicketCommentDto = {
    id: string;
    ticketId: string;
    authorUserId: string;
    body: string;
    createdAtUtc: string;
};
export type SearchTicketsParams = {
    overdueOnly?: boolean;
    search?: string;
    status?: TicketStatus | null;
    priority?: TicketPriority | null;
    assignedToUserId?: string | null;
    reporterUserId?: string | null;
    pageNumber?: number;
    pageSize?: number;
    sortBy?: string;
    sortDir?: "asc" | "desc";
};
export type CreateTicketInput = {
    category?: string;
    title: string;
    description?: string | null;
    priority?: TicketPriority;
    assignedToUserId?: string | null;
};
export type SlaTarget = {
    kind: "FirstResponse" | "Resolution";
    dueAtUtc: string;
    actualAtUtc: string | null;
    breachedAtUtc: string | null;
    status: "Pending" | "Met" | "Breached";
    escalation: "None" | "Disabled" | "AwaitingRecipient" | "Escalated";
    recipientId: string | null;
};
export type PolicyInput = {
    category: string;
    priority: TicketPriority;
    name: string;
    expectedVersion: number;
    active: boolean;
    firstResponseMinutes: number;
    resolutionMinutes: number;
    unitId: string;
    escalate: boolean;
    fallbackUserId: string | null;
};
export type SlaPolicy = Omit<PolicyInput, "expectedVersion"> & {
    id: string;
    version: number;
    current: boolean;
    changedAtUtc: string;
    changedBy: string;
};
export type SlaMetrics = {
    covered: number;
    uncovered: number;
    responsesMet: number;
    responsesBreached: number;
    resolutionsMet: number;
    resolutionsBreached: number;
    escalated: number;
    awaitingRecipient: number;
    asOfUtc: string;
};
export type SlaHistory = {
    action: "Applied" | "Responded" | "Resolved" | "Reopened" | "Breached" | "Escalated" | "AwaitingRecipient";
    target: SlaTarget["kind"] | null;
    atUtc: string;
    actorId: string | null;
    recipientId: string | null;
};

import { get, id as encode, params as query, send } from "./http";
export const TICKET_STATUSES:readonly TicketStatus[] = ["Open","InProgress","Resolved","Closed"];
export const TICKET_PRIORITIES:readonly TicketPriority[] = ["Low","Medium","High","Critical"];
const ticket = (key:string) => "/tickets/"+encode(key);

export function searchTickets(params?: SearchTicketsParams): Promise<PagedResponse<TicketDto>> {
  return get("/tickets"+query({pageNumber:1,pageSize:20,...params,overdueOnly:params?.overdueOnly || undefined}));
}

export function getTicketById(id: string): Promise<TicketDto> {
  return get(ticket(id));
}

export function createTicket(input: CreateTicketInput): Promise<string> {
  return send("POST","/tickets",{priority:"Medium",description:null,assignedToUserId:null,...input});
}

export function assignTicket(ticketId: string, assigneeUserId: string | null): Promise<string> {
  return send("POST",ticket(ticketId)+"/assign",{assigneeUserId});
}

export function resolveTicket(ticketId: string, resolutionNote?: string | null): Promise<string> {
  return send("POST",ticket(ticketId)+"/resolve",{resolutionNote:resolutionNote ?? null});
}

export function reopenTicket(ticketId: string): Promise<string> {
  return send("POST",ticket(ticketId)+"/reopen");
}

export function addTicketComment(ticketId: string, body: string): Promise<string> {
  return send("POST",ticket(ticketId)+"/comments",{body});
}

export function listTicketComments(ticketId: string): Promise<TicketCommentDto[]> {
  return get(ticket(ticketId)+"/comments");
}

export function listTrashedTickets(pageNumber?: number, pageSize?: number): Promise<PagedResponse<TicketDto>> {
  return get("/tickets/trash"+query({pageNumber:pageNumber??1,pageSize:pageSize??20}));
}

export function restoreTicket(ticketId: string): Promise<string> {
  return send("POST",ticket(ticketId)+"/restore");
}

export const getSlaMetrics: () => Promise<SlaMetrics> = () => get("/tickets/sla/metrics");

export const getSlaPolicies: () => Promise<SlaPolicy[]> = () => get("/tickets/sla/policies");

export const getSlaUnits: () => Promise<{
    id: string;
    name: string;
    arabicName: string | null;
}[]> = () => get("/tickets/sla/units");

export const saveSlaPolicy: (input: PolicyInput) => Promise<string> = input => send("POST","/tickets/sla/policies",input);

export const getSlaHistory: (ticketId: string) => Promise<SlaHistory[]> = ticketId => get(ticket(ticketId)+"/sla/history");
