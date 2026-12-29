export type UnitType = {
    id: string;
    name: string;
    arabicName?: string | null;
};
export type Unit = UnitType & {
    parentId: string | null;
    typeId: string;
    code: string;
    description: string | null;
    isActive: boolean;
    sortOrder: number;
};
export type UnitPage = {
    items: Unit[];
    totalCount: number;
};
export type Assignment = {
    id: string;
    userId: string;
    validFromUtc: string;
    validUntilUtc: string | null;
    isPrimary?: boolean;
    endedOnUtc?: string | null;
    revokedOnUtc?: string | null;
    includeDescendants?: boolean;
    permission?: string;
};
export type Change = {
    id: string;
    action: "Created" | "Updated" | "Moved" | "Activated" | "Deactivated" | "MemberAdded" | "MemberEnded" | "GrantAdded" | "GrantRevoked";
    createdOnUtc: string;
    createdBy: string | null;
    previousParentId: string | null;
    newParentId: string | null;
};
export type Capabilities = {
    manageRoots: boolean;
    manageHierarchy: boolean;
    manageMembers: boolean;
    manageGrants: boolean;
};
export type WriteRequest = {
    path: string;
    method?: "POST" | "PUT";
    body?: object;
};

import {get,send} from "./http";
const resource = (path:string) => "/organizations/"+path.replace(/^\/+/, "");
export const readOrganization = <T>(path:string) => get<T>(resource(path));
export const writeOrganization = ({path,method="POST",body}:WriteRequest) => send<string>(method,resource(path),body);
