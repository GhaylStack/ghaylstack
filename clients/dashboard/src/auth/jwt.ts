export type JwtClaims = {
    sub?: string;
    email?: string;
    name?: string;
    unique_name?: string;
    tenant?: string;
    permissions?: string[] | string;
    exp?: number;
    act_sub?: string;
    act_tenant?: string;
    act_name?: string;
};

export function decodeJwt(token?: string | null): JwtClaims | null {
  if (!token) return null;
  const parts = token.split(".");
  if (parts.length !== 3 || !/^[A-Za-z0-9_-]+$/.test(parts[1])) return null;
  try {
    const bytes = Uint8Array.from(atob(parts[1].replaceAll("-", "+").replaceAll("_", "/")), c => c.charCodeAt(0));
    const claims: unknown = JSON.parse(new TextDecoder("utf-8", {fatal:true}).decode(bytes));
    if (!claims || typeof claims !== "object" || Array.isArray(claims)) return null;
    const record = claims as Record<string, unknown>;
    for (const key of ["sub","email","name","unique_name","tenant","act_sub","act_tenant","act_name"]) {
      if (record[key] != null && typeof record[key] !== "string") return null;
    }
    return claims;
  } catch { return null; }
}
export function isTokenExpired(claims: JwtClaims | null, skewMs = 10_000) {
  return !claims || (typeof claims.exp === "number" && claims.exp * 1000 <= Date.now() + skewMs);
}
