export type AuditEventType = (typeof AuditEventType)[keyof typeof AuditEventType];
export type AuditSeverity = (typeof AuditSeverity)[keyof typeof AuditSeverity];
export type AuditTag = (typeof AuditTag)[keyof typeof AuditTag];
export type AuditSummaryDto = {
    id: string;
    occurredAtUtc: string;
    eventType: AuditEventType;
    severity: AuditSeverity;
    tenantId?: string | null;
    userId?: string | null;
    userName?: string | null;
    traceId?: string | null;
    correlationId?: string | null;
    requestId?: string | null;
    source?: string | null;
    tags: number | string;
};
export type AuditDetailDto = AuditSummaryDto & {
    receivedAtUtc: string;
    spanId?: string | null;
    payload: unknown;
};
export type AuditSummaryAggregateDto = {
    eventsByType: Record<string, number>;
    eventsBySeverity: Record<string, number>;
    eventsBySource: Record<string, number>;
    eventsByTenant: Record<string, number>;
};
export type PagedResponse<T> = {
    items: T[];
    pageNumber: number;
    pageSize: number;
    totalCount: number;
    totalPages: number;
};
export type ListAuditsQuery = {
    pageNumber?: number;
    pageSize?: number;
    fromUtc?: string;
    toUtc?: string;
    tenantId?: string;
    userId?: string;
    eventType?: AuditEventType;
    excludeEventType?: AuditEventType;
    severity?: AuditSeverity;
    tags?: number;
    source?: string;
    correlationId?: string;
    traceId?: string;
    search?: string;
    sort?: string;
};

import {activeLanguage} from "@/i18n";
import {get,id as encode,params} from "./http";
export const AuditEventType = {None:"None",EntityChange:"EntityChange",Security:"Security",Activity:"Activity",Exception:"Exception"} as const;
export const AUDIT_EVENT_TYPE_LABELS = {...AuditEventType,EntityChange:"Entity change"};
export const AuditSeverity = {None:"None",Trace:"Trace",Debug:"Debug",Information:"Information",Warning:"Warning",Error:"Error",Critical:"Critical"} as const;
export const AUDIT_SEVERITY_LABELS = {...AuditSeverity};
export const AuditTag = {None:0,PiiMasked:1,OutOfQuota:2,Sampled:4,RetainedLong:8,HealthCheck:16,Authentication:32,Authorization:64} as const;
export const AUDIT_TAG_LABELS = Object.entries(AuditTag).filter(([,flag]) => flag !== 0).map(([name,flag])=>({name,flag}));

export function severityRank(severity: AuditSeverity): number {
  return Object.values(AuditSeverity).indexOf(severity);
}

export function decodeTags(value: AuditSummaryDto["tags"]): string[] {
  if (typeof value === "string" && !/^-?\d+$/.test(value.trim())) {
    const names = new Set(value.split(",").map(name => name.trim()));
    return AUDIT_TAG_LABELS.filter(tag => names.has(tag.name)).map(tag => tag.name);
  }
  const mask = Number(value);
  if (!Number.isSafeInteger(mask)) return [];
  return AUDIT_TAG_LABELS.filter(tag => (mask & tag.flag) !== 0).map(tag => tag.name);
}

export function auditPredicate(row: Pick<AuditSummaryDto, "eventType" | "source">): string {
  const source = row.source?.trim()?.split(/[.\\/]/).filter(Boolean).at(-1)?.replace(/(Command|Handler|Request)$/,"");
  if (row.eventType==="EntityChange" && source?.endsWith("DbContext")) {
    const module = source.slice(0,-"DbContext".length).replace(/([a-z])([A-Z])/g,"$1 $2").toLowerCase();
    if (activeLanguage()==="ar-OM") {
      const names:Record<string,string> = {catalog:"الكتالوج",identity:"الهوية",billing:"الفوترة",tickets:"التذاكر",files:"الملفات",chat:"المحادثات",workflows:"سير العمل",organizations:"المؤسسات"};
      return module ? "عدّل سجلات "+(names[module] ?? module) : "عدّل السجلات";
    }
    return module ? "changed "+module+" records" : "changed records";
  }
  return source ? source.replace(/([a-z])([A-Z])/g,"$1 $2") : AUDIT_EVENT_TYPE_LABELS[row.eventType] ?? row.eventType;
}

export function listAudits(query: ListAuditsQuery, signal?: AbortSignal): Promise<PagedResponse<AuditSummaryDto>> {
  return get("/audits"+params(query,true),{signal});
}

export function getAuditById(id: string, signal?: AbortSignal): Promise<AuditDetailDto> {
  return get("/audits/"+encode(id),{signal});
}

export function getAuditSummary(query: {
    fromUtc?: string;
    toUtc?: string;
    tenantId?: string;
}, signal?: AbortSignal): Promise<AuditSummaryAggregateDto> {
  return get("/audits/summary"+params(query,true),{signal});
}

export function getAuditsByCorrelation(correlationId: string, query?: {
    fromUtc?: string;
    toUtc?: string;
}, signal?: AbortSignal): Promise<AuditSummaryDto[]> {
  return get("/audits/by-correlation/"+encode(correlationId)+params(query,true),{signal});
}
