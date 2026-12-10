// The GhaylStack segment is substituted with each generated project's name by the
// .NET template (for example FMS or OMAN). Browser storage is origin-scoped, not
// project-scoped: never reuse a prior app's tokens on the same localhost port.
// Legacy storage keys are intentionally NOT imported or cleared, to avoid crossing
// application boundaries and signing another local project out.
const ACCESS_KEY = "GhaylStack.admin.accessToken";
const REFRESH_KEY = "GhaylStack.admin.refreshToken";
const TENANT_KEY = "GhaylStack.admin.tenant";
const PERMS_KEY = "GhaylStack.admin.permissions";

type Listener = () => void;

const listeners = new Set<Listener>();

function emit() {
  for (const listener of listeners) listener();
}

function readTokenValue(key: string): string | null {
  try {
    return localStorage.getItem(key);
  } catch {
    // A browser policy can disable storage. Treat the session as signed out.
    return null;
  }
}

export const tokenStore = {
  getAccessToken: () => readTokenValue(ACCESS_KEY),
  getRefreshToken: () => readTokenValue(REFRESH_KEY),
  getTenant: () => readTokenValue(TENANT_KEY),

  /**
   * Permissions are fetched separately from the JWT (the token only carries
   * role names — see GetCurrentUserPermissionsEndpoint server-side). Cached
   * here so route guards can read them synchronously; refreshed on each login.
   */
  getPermissions(): string[] {
    try {
      const raw = localStorage.getItem(PERMS_KEY);
      if (!raw) return [];
      const parsed = JSON.parse(raw) as unknown;
      return Array.isArray(parsed) ? parsed.filter((p): p is string => typeof p === "string") : [];
    } catch {
      return [];
    }
  },

  setPermissions(permissions: string[]) {
    localStorage.setItem(PERMS_KEY, JSON.stringify(permissions));
    emit();
  },

  setTokens(accessToken: string, refreshToken: string) {
    localStorage.setItem(ACCESS_KEY, accessToken);
    localStorage.setItem(REFRESH_KEY, refreshToken);
    emit();
  },

  setTenant(tenant: string) {
    localStorage.setItem(TENANT_KEY, tenant);
    emit();
  },

  clear() {
    localStorage.removeItem(ACCESS_KEY);
    localStorage.removeItem(REFRESH_KEY);
    localStorage.removeItem(PERMS_KEY);
    emit();
  },

  subscribe(listener: Listener) {
    listeners.add(listener);
    return () => {
      listeners.delete(listener);
    };
  },
};
