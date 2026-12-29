import { apiFetch, ApiRequestError } from "@/lib/api-client"

export type TokenResponse = {
    accessToken: string;
    refreshToken: string;
    accessTokenExpiresAt: string;
    refreshTokenExpiresAt: string;
};

export function issueToken(input: { email: string, password: string, tenant: string, twoFactorCode?: string }) {
  const { tenant, ...payload } = input
  return apiFetch<TokenResponse>("/identity/token/issue", {
    method: "POST",
    headers: { tenant, "x-ghayl-app": "admin" },
    skipAuth: true,
    body: JSON.stringify(payload),
  })
}

function challenge(error: unknown, code: string) {
  return error instanceof ApiRequestError && error.status === 401 && error.problem?.code === code
}

export const isTwoFactorRequiredError = (error: unknown) => challenge(error, "Identity.TwoFactorRequired")
export const isTwoFactorInvalidError = (error: unknown) => challenge(error, "Identity.TwoFactorInvalid")
