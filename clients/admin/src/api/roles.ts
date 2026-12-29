import { apiFetch } from "@/lib/api-client"
import { post, segment } from "./transport"

export type RoleDto = {
    id: string;
    name: string;
    description?: string | null;
    permissions?: string[] | null;
};
export type UpsertRoleInput = {
    id: string;
    name: string;
    description?: string | null;
};
export type UpdateRolePermissionsInput = {
    roleId: string;
    permissions: string[];
};

const roles = "/identity/roles"
const permissions = (id: string) => "/identity/" + segment(id) + "/permissions"

export async function listRoles(): Promise<RoleDto[]> {
  const data = await apiFetch<RoleDto[] | { items: RoleDto[] }>(roles)
  return Array.isArray(data) ? data : data.items
}

export const getRole = (id: string) => apiFetch<RoleDto>(roles + "/" + segment(id))
export const getRoleWithPermissions = (id: string) => apiFetch<RoleDto>(permissions(id))
export const upsertRole = (input: UpsertRoleInput) => post<RoleDto>(roles, input)
export const deleteRole = (id: string) => apiFetch<void>(roles + "/" + segment(id), { method: "DELETE" })

export function updateRolePermissions(input: UpdateRolePermissionsInput) {
  return apiFetch<string>(permissions(input.roleId), { method: "PUT", body: JSON.stringify(input) })
}
