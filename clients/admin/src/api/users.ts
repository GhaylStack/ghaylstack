import type { PagedResponse } from "@/lib/api-types"
import { apiFetch } from "@/lib/api-client"
import { post, segment, search } from "./transport"
import { ApiRequestError } from "@/lib/api-client"
import { currentSession } from "@/auth/token-store"

export type UserDto = {
    id: string;
    userName?: string | null;
    firstName?: string | null;
    lastName?: string | null;
    email?: string | null;
    isActive: boolean;
    emailConfirmed: boolean;
    phoneNumber?: string | null;
    imageUrl?: string | null;
    twoFactorEnabled?: boolean;
    locale?: string | null;
};
export type UserRoleDto = {
    roleId: string;
    roleName: string;
    description?: string | null;
    enabled: boolean;
};
export type SearchUsersParams = {
    pageNumber?: number;
    pageSize?: number;
    sort?: string;
    search?: string;
    isActive?: boolean;
    emailConfirmed?: boolean;
    roleId?: string;
    tenantId?: string;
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
export type UpdateMyProfileInput = {
    firstName?: string | null;
    lastName?: string | null;
    phoneNumber?: string | null;
    locale?: string | null;
};

const profile = "/identity/profile"
const userPath = (id: string) => "/identity/users/" + segment(id)

export async function getMyPermissions(): Promise<string[]> {
  const grants = await apiFetch<unknown>("/identity/permissions")
  return Array.isArray(grants) && grants.every(p => typeof p === "string") ? grants : []
}

export function getMyProfile() {
  return apiFetch<UserDto>(profile)
}

export function setProfileImage(imageUrl: string | null) {
  return apiFetch<void>(profile + "/image", { method: "PUT", body: JSON.stringify({ imageUrl }) })
}

// Always read the version we are about to edit. A locale-only change must even
// preserve phone numbers which a new contact form would no longer accept.
export async function updateMyProfile(input: UpdateMyProfileInput): Promise<void> {
  const session = currentSession()
  for (let round = 0; round < 2; round++) {
    const headers = new Headers()
    const base = await apiFetch<UserDto>(profile, {
      signal: session,
      onResponse: response => {
        const etag = response.headers.get("ETag")
        if (etag) headers.set("If-Match", etag.replace(/^W\//i, ""))
      },
    })
    const body = {
      id: base.id,
      firstName: input.firstName === undefined ? base.firstName : input.firstName,
      lastName: input.lastName === undefined ? base.lastName : input.lastName,
      phoneNumber: input.phoneNumber === undefined ? base.phoneNumber : input.phoneNumber,
      locale: input.locale === undefined ? base.locale : input.locale,
      deleteCurrentImage: false,
    }
    try {
      return await apiFetch<void>(profile, { signal: session, method: "PUT", headers, body: JSON.stringify(body) })
    } catch (error) {
      if (round || !(error instanceof ApiRequestError && error.status === 412)) throw error
    }
  }
}

export function changePassword(input: { password: string, newPassword: string, confirmNewPassword: string }) {
  return post<string>("/identity/change-password", input)
}

export function searchUsers(params: SearchUsersParams = {}) {
  const { pageNumber = 1, pageSize = 10, tenantId } = params
  const path = search("/identity/users/search", {
    PageNumber: pageNumber, PageSize: pageSize, Sort: params.sort, Search: params.search?.trim(),
    IsActive: params.isActive, EmailConfirmed: params.emailConfirmed, RoleId: params.roleId,
  })
  return apiFetch<PagedResponse<UserDto>>(path, { headers: tenantId ? { tenant: tenantId } : undefined })
}

export const getUser = (id: string) => apiFetch<UserDto>(userPath(id))
export const getUserRoles = (id: string) => apiFetch<UserRoleDto[]>(userPath(id) + "/roles")
export const registerUser = (input: RegisterUserInput) => post<RegisterUserResponse>("/identity/register", input)

export function toggleUserStatus(id: string, activateUser: boolean) {
  return apiFetch<void>(userPath(id), { method: "PATCH", body: JSON.stringify({ userId: id, activateUser }) })
}

export function assignUserRoles(id: string, roles: UserRoleDto[]) {
  return post<string>(userPath(id) + "/roles", { userId: id, userRoles: roles })
}

type Mailbox = { email: string, tenant: string }
export function requestPasswordReset({ email, tenant }: Mailbox) {
  return post<void>("/identity/forgot-password", { email }, { skipAuth: true, headers: { tenant } })
}

export function resetPassword({ tenant, ...body }: Mailbox & { password: string, token: string }) {
  return post<void>("/identity/reset-password", body, { skipAuth: true, headers: { tenant } })
}

export function confirmEmail(input: { userId: string, code: string, tenant: string }) {
  return apiFetch<string>(search("/identity/confirm-email", input), { skipAuth: true, headers: { tenant: input.tenant } })
}
