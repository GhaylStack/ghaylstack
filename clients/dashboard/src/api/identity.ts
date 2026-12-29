import type { PagedResponse } from "@/api/catalog";
export type UserDto = {
    id?: string;
    userName?: string;
    firstName?: string;
    lastName?: string;
    email?: string;
    isActive: boolean;
    emailConfirmed: boolean;
    phoneNumber?: string;
    imageUrl?: string;
    twoFactorEnabled?: boolean;
    locale?: string | null;
};
export type UserRoleDto = {
    roleId?: string;
    roleName?: string;
    description?: string;
    enabled: boolean;
};
export type RoleDto = {
    id: string;
    name: string;
    description?: string | null;
    permissions?: string[] | null;
};
export type SearchUsersParams = {
    pageNumber?: number;
    pageSize?: number;
    sort?: string;
    search?: string;
    isActive?: boolean | null;
    emailConfirmed?: boolean | null;
    roleId?: string | null;
};
export type RegisterUserInput = {
    firstName: string;
    lastName: string;
    email: string;
    userName: string;
    password: string;
    confirmPassword: string;
    phoneNumber?: string;
};
export type RegisterUserResponse = {
    userId: string;
    message?: string;
};
export type UpsertRoleInput = {
    id: string;
    name: string;
    description?: string;
};
export type PermissionCatalogEntryDto = {
    name: string;
    description: string;
    resource: string;
    action: string;
    isBasic: boolean;
    isRoot: boolean;
};
export type AdminUserSessionDto = {
    id: string;
    userId?: string | null;
    userName?: string | null;
    userEmail?: string | null;
    ipAddress?: string | null;
    deviceType?: string | null;
    browser?: string | null;
    browserVersion?: string | null;
    operatingSystem?: string | null;
    osVersion?: string | null;
    createdAt: string;
    lastActivityAt: string;
    expiresAt: string;
    isActive: boolean;
    isCurrentSession: boolean;
};
export type GroupDto = {
    id: string;
    name: string;
    description?: string | null;
    isDefault: boolean;
    isSystemGroup: boolean;
    memberCount: number;
    roleIds?: string[] | null;
    roleNames?: string[] | null;
    createdAt: string;
};
export type GroupMemberDto = {
    userId: string;
    userName?: string | null;
    email?: string | null;
    firstName?: string | null;
    lastName?: string | null;
    addedAt: string;
    addedBy?: string | null;
};
export type CreateGroupInput = {
    name: string;
    description?: string;
    isDefault: boolean;
    roleIds?: string[];
};
export type UpdateGroupInput = {
    name: string;
    description?: string;
    isDefault: boolean;
    roleIds?: string[];
};
export type ImpersonationResponse = {
    accessToken: string;
    accessTokenExpiresAt: string;
    actorUserId: string;
    actorTenantId: string;
    impersonatedUserId: string;
    impersonatedTenantId: string;
};
export type EndImpersonationResponse = {
    accessToken: string;
    refreshToken: string;
    refreshTokenExpiresAt: string;
    accessTokenExpiresAt: string;
};
export type UpdateProfileInput = {
    profile: UserDto;
    expectedETag: string | null;
    firstName: string | null;
    lastName: string | null;
    phoneNumber: string | null;
    locale: string | null;
};
export type TwoFactorEnrollmentResponse = {
    sharedKey: string;
    authenticatorUri: string;
};

import { get, send, id as encode, params as query } from "./http";
import { arrayOf } from "./http";
const user = (id:string) => "/identity/users/"+encode(id);
const group = (id:string) => "/identity/groups/"+encode(id);
export function searchUsers(params?: SearchUsersParams): Promise<PagedResponse<UserDto>> {
  return get("/identity/users/search"+query({pageNumber:1,pageSize:20,...params,search:params?.search?.trim()},true));
}

export function getUserById(id: string): Promise<UserDto> {
  return get(user(id));
}

export function getUserRoles(id: string): Promise<UserRoleDto[]> {
  return get(user(id)+"/roles");
}

export function assignUserRoles(userId: string, userRoles: UserRoleDto[]): Promise<string> {
  return send("POST",user(userId)+"/roles",{userId,userRoles});
}

export function toggleUserStatus(userId: string, activate: boolean): Promise<void> {
  return send("PATCH",user(userId),{userId,activateUser:activate});
}

export function deleteUser(userId: string): Promise<void> {
  return send("DELETE",user(userId));
}

export function confirmUserEmail(userId: string): Promise<void> {
  return send("POST",user(userId)+"/confirm-email");
}

export function resendUserConfirmationEmail(userId: string): Promise<void> {
  return send("POST",user(userId)+"/resend-confirmation-email");
}

export function setProfileImage(imageUrl: string | null): Promise<void> {
  return send("PUT","/identity/profile/image",{imageUrl});
}

export function getMyPermissions(): Promise<string[]> {
  return get<unknown>("/identity/permissions").then(value =>
    Array.isArray(value) && value.every(item => typeof item === "string") ? value : []);
}

export function registerUser(input: RegisterUserInput): Promise<RegisterUserResponse> {
  return send("POST","/identity/register",input);
}

export function listRoles(): Promise<RoleDto[]> {
  return get<RoleDto[]|{items:RoleDto[]}>("/identity/roles").then(arrayOf<RoleDto>);
}

export function getRoleWithPermissions(id: string): Promise<RoleDto> {
  return get("/identity/"+encode(id)+"/permissions");
}

export function upsertRole(input: UpsertRoleInput): Promise<RoleDto> {
  return send("POST","/identity/roles",input);
}

export function updateRolePermissions(roleId: string, permissions: string[]): Promise<string> {
  return send("PUT","/identity/"+encode(roleId)+"/permissions",{roleId,permissions});
}

export function deleteRole(id: string): Promise<void> {
  return send("DELETE","/identity/roles/"+encode(id));
}

export function getPermissionsCatalog(): Promise<PermissionCatalogEntryDto[]> {
  return get("/identity/permissions/catalog");
}

export function getUserSessionsAdmin(userId: string): Promise<AdminUserSessionDto[]> {
  return get(user(userId)+"/sessions");
}

export function adminRevokeUserSession(userId: string, sessionId: string): Promise<void> {
  return send("DELETE",user(userId)+"/sessions/"+encode(sessionId));
}

export function adminRevokeAllUserSessions(userId: string): Promise<{
    revokedCount: number;
}> {
  return send("POST",user(userId)+"/sessions/revoke-all",{});
}

export function listGroups(search?: string): Promise<GroupDto[]> {
  return get<GroupDto[]|{items:GroupDto[]}>("/identity/groups"+query({search})).then(arrayOf<GroupDto>);
}

export function getGroupById(id: string): Promise<GroupDto> {
  return get(group(id));
}

export function createGroup(input: CreateGroupInput): Promise<GroupDto> {
  return send("POST","/identity/groups",input);
}

export function updateGroup(id: string, input: UpdateGroupInput): Promise<GroupDto> {
  return send("PUT",group(id),input);
}

export function deleteGroup(id: string): Promise<void> {
  return send("DELETE",group(id));
}

export function getGroupMembers(groupId: string): Promise<GroupMemberDto[]> {
  return get(group(groupId)+"/members");
}

export function addUsersToGroup(groupId: string, userIds: string[]): Promise<{
    addedCount: number;
    alreadyMemberUserIds: string[];
}> {
  return send("POST",group(groupId)+"/members",{userIds});
}

export function removeUserFromGroup(groupId: string, userId: string): Promise<void> {
  return send("DELETE",group(groupId)+"/members/"+encode(userId));
}

export function startImpersonation(input: {
    targetUserId: string;
    targetTenantId: string;
    reason?: string;
}): Promise<ImpersonationResponse> {
  return send("POST","/identity/impersonation/start",input);
}

export function endImpersonation(): Promise<EndImpersonationResponse> {
  return send("POST","/identity/impersonation/end",{});
}

export function getMyProfileWithETag(): Promise<{
    profile: UserDto;
    etag: string | null;
}> {
  let etag:string|null = null;
  return get<UserDto>("/identity/profile",{onResponse:res => { etag = res.headers.get("etag"); }})
    .then(profile => ({profile, etag}));
}

export function updateMyProfile(input: UpdateProfileInput): Promise<void> {
  const {profile,expectedETag,firstName,lastName,phoneNumber,locale} = input;
  const headers = new Headers();
  if (expectedETag) headers.set("If-Match",expectedETag.replace(/^W\//i,""));
  return send("PUT","/identity/profile",{
    id:profile.id, firstName, lastName, phoneNumber, locale, deleteCurrentImage:false,
  },{headers});
}

export function requestPasswordReset(input: {
    email: string;
    tenant: string;
}): Promise<void> {
  const {tenant,email} = input;
  return send("POST","/identity/forgot-password",{email},{skipAuth:true,headers:{tenant}});
}

export function resetPassword(input: {
    email: string;
    password: string;
    token: string;
    tenant: string;
}): Promise<void> {
  const {tenant,...body} = input;
  return send("POST","/identity/reset-password",body,{skipAuth:true,headers:{tenant}});
}

export function confirmEmail(input: {
    userId: string;
    code: string;
    tenant: string;
}): Promise<string> {
  return get("/identity/confirm-email"+query(input),{skipAuth:true,headers:{tenant:input.tenant}});
}

export function changePassword(input: {
    password: string;
    newPassword: string;
    confirmNewPassword: string;
}): Promise<void> {
  return send("POST","/identity/change-password",input);
}

export function enrollTwoFactor(): Promise<TwoFactorEnrollmentResponse> {
  return send("POST","/identity/2fa/enroll",{});
}

export function verifyEnrollTwoFactor(code: string): Promise<{
    success: boolean;
}> {
  return send("POST","/identity/2fa/verify",{code});
}

export function disableTwoFactor(currentPassword: string): Promise<{
    success: boolean;
}> {
  return send("POST","/identity/2fa/disable",{currentPassword});
}
