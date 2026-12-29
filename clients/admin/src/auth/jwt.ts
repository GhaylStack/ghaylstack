export type JwtClaims = {
    sub?: string;
    email?: string;
    name?: string;
    tenant?: string;
    permissions?: string[] | string;
    exp?: number;
    [key: string]: unknown;
};

export function decodeJwt(token: string | null | undefined): JwtClaims | null {
  const parts = token?.split(".")
  if (!parts || parts.length !== 3 || !parts[0] || !parts[1]) return null
  try {
    const data = atob(parts[1].replaceAll("-", "+").replaceAll("_", "/"))
    const bytes = Uint8Array.from(data, char => char.charCodeAt(0))
    const parsed = JSON.parse(new TextDecoder("utf-8", { fatal: true }).decode(bytes))
    return parsed && typeof parsed === "object" && !Array.isArray(parsed) ? parsed : null
  } catch {
    return null
  }
}

export function isTokenExpired(claims: JwtClaims | null, skewMs = 10000) {
  return !claims || (typeof claims.exp === "number" && claims.exp * 1000 <= Date.now() + skewMs)
}
