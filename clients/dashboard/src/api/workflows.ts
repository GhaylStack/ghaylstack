export type Step = {
    name: string;
    assigneeKind: "User" | "Role" | "Unit";
    targetId: string;
};
export type Definition = {
    id: string;
    familyId: string;
    unitId: string;
    version: number;
    name: string;
    preventSelfApproval: boolean;
    active: boolean;
    steps: Step[];
};
export type Status = "Draft" | "Submitted" | "Pending" | "Approved" | "Rejected" | "Returned" | "Cancelled";
export type Action = "Submit" | "Approve" | "Reject" | "Return" | "Cancel";
export type RequestRow = {
    id: string;
    versionId: string;
    unitId: string;
    requesterId: string;
    subject: string;
    sourceType: string | null;
    sourceId: string | null;
    status: Status;
    step: number;
    revision: number;
};
export type Decision = {
    revision: number;
    action: Action | "Create" | "Queue";
    status: Status;
    step: number;
    actorId: string;
    grantorId: string | null;
    delegationId: string | null;
    comment: string | null;
    at: string;
};
export type Details = {
    request: RequestRow;
    definition: Definition;
    history: Decision[];
    attachments: string[];
    canDecide: boolean;
    canEdit: boolean;
};
export type Grant = {
    id: string;
    unitId: string;
    grantorId: string;
    delegateId: string;
    permission: string;
    startsAt: string;
    endsAt: string;
    revokedAt: string | null;
};

import {get,send} from "./http";
const resource = (path:string) => "/workflows/"+path.replace(/^\/+/, "");
export const readWorkflow = <T>(path:string) => get<T>(resource(path));
export const writeWorkflow = ({path,body}:{path:string;body:object}) => send<string>("POST",resource(path),body);
