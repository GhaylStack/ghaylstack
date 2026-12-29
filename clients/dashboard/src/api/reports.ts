export type ReportFormat = "pdf" | "xlsx" | "csv" | "print";
export type Parameters = {
    from?: string;
    to?: string;
    status?: string;
    priority?: string;
    unitId?: string;
    page?: number;
    pageSize?: number;
};
export type Definition = {
    id: string;
    name: string;
    description: string;
    columns: {
        key: string;
        label: string;
        type: string;
    }[];
    formats: ReportFormat[];
    filters: string[];
    maxPreviewSize: number;
    maxExportRows: number;
    permissions: string[];
};
export type Result = {
    rows: (string | number | boolean | null)[][];
    totalCount: number;
    totals: {
        label: string;
        value: number;
    }[];
};

import {get,id as encode,send} from "./http";
const report = (id:string) => "/reports/"+encode(id);
export const listReports = () => get<Definition[]>("/reports");
export const listUnits = (id:string) => get<{id:string;name:string}[]>(report(id)+"/units");
export const preview = (id:string,parameters:Parameters,signal?:AbortSignal) =>
  send<Result>("POST",report(id)+"/preview",parameters,{signal});
export function exportReport({id,format,parameters}:{id:string;format:ReportFormat;parameters:Parameters}) {
  const filters = {...parameters};
  delete filters.page;
  delete filters.pageSize;
  return send<Blob>("POST",report(id)+"/export/"+encode(format),filters,{timeoutMs:310000,responseType:"blob"});
}
