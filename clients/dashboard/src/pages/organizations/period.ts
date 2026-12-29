import type {Assignment} from "@/api/organizations";
export type Period = "revoked"|"ended"|"expired"|"scheduled"|"expiring"|"current";
export function period(row:Assignment,now:number):Period {
  if(row.revokedOnUtc)return "revoked";
  if(row.endedOnUtc)return "ended";
  const start=Date.parse(row.validFromUtc);
  const end=row.validUntilUtc ? Date.parse(row.validUntilUtc):Infinity;
  if(!Number.isFinite(start) || Number.isNaN(end) || end<=now)return "expired";
  if(start>now)return "scheduled";
  return end-now<=7*86400000 ? "expiring":"current";
}
export function closed(status:Period) {
  return status==="revoked" || status==="ended" || status==="expired";
}
export function dateInput(date:Date){
  return new Date(date.valueOf()-date.getTimezoneOffset()*60000).toISOString().slice(0,16);
}
export const grantLabels:Record<string,string> = {
  "Permissions.Workflows.Approve":"scopeApprove",
  "Permissions.Workflows.Delegate":"scopeDelegate",
  "Permissions.Workflows.ManageDefinitions":"scopeManageDefinitions",
  "Permissions.Workflows.Request":"scopeRequest",
  "Permissions.Tickets.View":"scopeTicketView",
  "Permissions.Tickets.Respond":"scopeTicketRespond",
};
