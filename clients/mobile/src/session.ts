export type Tokens = {
  accessToken: string;
  refreshToken: string;
  accessTokenExpiresAt: string;
  refreshTokenExpiresAt: string;
};

export type Stored = {
  origin: string;
  tenant: string;
  refreshToken: string;
  refreshTokenExpiresAt: string;
};

export type Vault = {
  read(): Promise<Stored | null>;
  write(record: Stored | null): Promise<void>;
};

export class ApiError extends Error {
  status: number;
  code: string;

  constructor(status: number, code = "") {
    super("Request failed");
    this.status = status;
    this.code = code;
  }
}

export function refreshRejected(error: unknown): boolean {
  return error instanceof ApiError && [400, 401, 403].includes(error.status);
}

const loopback = new Set(["localhost", "127.0.0.1", "[::1]", "10.0.2.2"]);

export function apiOrigin(raw: string, development: boolean): string {
  const source = raw.trim();
  const match = /^https?:\/\/([^/?#\\@\s]+)\/?$/i.exec(source);
  if (match) {
    const parsed = new URL(source);
    const host = match[1].replace(/:\d+$/, "").toLowerCase();
    const local = development && loopback.has(host) && host === parsed.hostname;
    if (parsed.protocol === "https:" || (parsed.protocol === "http:" && local)) {
      return parsed.origin;
    }
  }
  throw new Error("Invalid API origin");
}

const prefix = "/api/v1/";

function endpoint(origin: string, path: string): string {
  if (!origin || !path.startsWith(prefix) || /[\\#\u0000-\u001f]/.test(path)) {
    throw new Error("Invalid API path");
  }
  const resource = path.split("?", 1)[0];
  const parsed = new URL(path, origin);
  if (
    parsed.origin !== origin ||
    !parsed.pathname.startsWith(prefix) ||
    /(?:^|\/)(?:\.|%2e){1,2}(?:\/|$)|%(?:2f|5c|25)/i.test(resource)
  ) {
    throw new Error("Invalid API path");
  }
  return parsed.href;
}

function present(value: unknown): value is string {
  return typeof value === "string" && value.trim().length > 0;
}

function validRenewal(value: Pick<Stored, "refreshToken" | "refreshTokenExpiresAt">): boolean {
  return (
    present(value?.refreshToken) &&
    present(value.refreshTokenExpiresAt) &&
    Number.isFinite(Date.parse(value.refreshTokenExpiresAt))
  );
}

// JWT claims here are only a scheduling hint. The server authenticates every call.
function expiry(jwt: string): string {
  try {
    const payload = jwt.split(".")[1].replace(/-/g, "+").replace(/_/g, "/");
    const { exp } = JSON.parse(atob(payload.padEnd(Math.ceil(payload.length / 4) * 4, "=")));
    if (Number.isFinite(exp)) return new Date(exp * 1000).toISOString();
  } catch {
    // Unknown expiry requires a fresh token before the next protected request.
  }
  return new Date(0).toISOString();
}

type Rotation = {
  token: string;
  refreshToken: string;
  refreshTokenExpiryTime: string;
};

function post(data: unknown, headers?: Record<string, string>): RequestInit {
  return { method: "POST", headers, body: JSON.stringify(data) };
}

function decode(text: string): unknown {
  if (!text.trim()) return undefined;
  try {
    return JSON.parse(text);
  } catch {
    return text;
  }
}

export class Session {
  readonly origin: string;
  private vault: Vault;
  private transport: typeof fetch;
  private cleanup: () => Promise<void>;
  private pending: Promise<void> = Promise.resolve();
  private rotating?: Promise<string>;
  private tokens?: Tokens;
  private controller = new AbortController();
  private epoch = 0;
  tenant = "";
  language = "en";
  changed: () => void = () => {};

  constructor(origin: string, vault: Vault, cleanup: () => Promise<void>, transport = fetch) {
    this.origin = origin ? apiOrigin(origin, true) : "";
    this.vault = vault;
    this.transport = transport;
    this.cleanup = cleanup;
  }

  setLanguage(language: string) {
    this.language = language === "ar" ? "ar" : "en";
  }

  get signal(): AbortSignal {
    return this.controller.signal;
  }

  get active(): boolean {
    return this.tokens !== undefined;
  }

  private check(epoch: number) {
    if (epoch !== this.epoch) throw new ApiError(401);
  }

  // SecureStore operations cannot be aborted. Queue erasure behind any previous
  // write and wait for the queue before publishing a new identity.
  private persist(record: Stored | null): Promise<void> {
    const commit = this.pending.then(() => this.vault.write(record));
    this.pending = commit.catch(() => {});
    return commit;
  }

  private async accept(epoch: number, tenant: string, tokens: Tokens): Promise<string> {
    this.check(epoch);
    if (!present(tokens?.accessToken) || !validRenewal(tokens) || !present(tenant)) {
      throw new ApiError(401);
    }
    await this.persist({
      origin: this.origin,
      tenant,
      refreshToken: tokens.refreshToken,
      refreshTokenExpiresAt: tokens.refreshTokenExpiresAt,
    });
    this.check(epoch);
    const activation = !this.active;
    this.tokens = tokens;
    this.tenant = tenant;
    if (activation) this.changed();
    return tokens.accessToken;
  }

  private async send<T>(
    path: string,
    options: RequestInit,
    tenant: string,
    bearer?: string,
  ): Promise<T> {
    const url = endpoint(this.origin, path);
    const epoch = this.epoch;
    const headers = new Headers(options.headers);
    headers.set("tenant", tenant);
    headers.set("Accept-Language", this.language);
    if (options.body != null) headers.set("Content-Type", "application/json");
    if (bearer) headers.set("Authorization", "Bearer " + bearer);
    else headers.delete("Authorization");

    const session = this.signal;
    const outer = options.signal;
    const controller = new AbortController();
    const abort = () => controller.abort();
    const stopped = new Promise<never>((_, reject) => {
      controller.signal.addEventListener(
        "abort",
        () => {
          reject(session.aborted ? new ApiError(401) : new Error("Request cancelled"));
        },
        { once: true },
      );
    });
    session.addEventListener("abort", abort);
    outer?.addEventListener("abort", abort);
    const timer = setTimeout(abort, 20_000);
    const execute = async () => {
      const response = await this.transport(url, {
        ...options,
        headers,
        redirect: "error",
        credentials: "omit",
        signal: controller.signal,
      });
      this.check(epoch);
      if (response.redirected || (response.status >= 300 && response.status < 400)) {
        throw new ApiError(response.status);
      }
      const data = decode(await response.text());
      this.check(epoch);
      if (!response.ok) {
        const code = (data as { code?: unknown } | null)?.code;
        throw new ApiError(response.status, typeof code === "string" ? code : "");
      }
      return data as T;
    };
    try {
      if (outer?.aborted) throw new Error("Request cancelled");
      const result = await Promise.race([execute(), stopped]);
      this.check(epoch);
      return result;
    } finally {
      clearTimeout(timer);
      session.removeEventListener("abort", abort);
      outer?.removeEventListener("abort", abort);
    }
  }

  async login(tenant: string, email: string, password: string, twoFactorCode?: string) {
    const departing = this.clear();
    const epoch = this.epoch;
    await departing;
    this.check(epoch);
    const organization = tenant.trim();
    const tokens = await this.send<Tokens>(
      prefix + "identity/token/issue",
      post(
        { email: email.trim(), password, ...(twoFactorCode ? { twoFactorCode } : {}) },
        { "x-ghayl-app": "dashboard" },
      ),
      organization,
    );
    await this.accept(epoch, organization, tokens);
  }

  async restore() {
    const epoch = this.epoch;
    await this.pending;
    if (this.active || epoch !== this.epoch) return;
    let stored: Stored | null;
    try {
      stored = await this.vault.read();
    } catch (error) {
      if (epoch !== this.epoch) return;
      if (refreshRejected(error)) await this.clear();
      throw error;
    }
    if (epoch !== this.epoch) return;
    if (!stored) {
      await this.cleanup();
      return;
    }
    if (
      !this.origin ||
      stored.origin !== this.origin ||
      !present(stored.tenant) ||
      !validRenewal(stored) ||
      Date.parse(stored.refreshTokenExpiresAt) <= Date.now()
    ) {
      await this.clear();
      return;
    }
    await this.rotate(stored);
  }

  private rotate(saved?: Stored): Promise<string> {
    if (this.rotating) return this.rotating;
    const epoch = this.epoch;
    const tenant = saved?.tenant ?? this.tenant;
    const renew = async (): Promise<string> => {
      const current = this.tokens;
      if (!saved && !current) throw new ApiError(401);
      try {
        const dto = await this.send<Rotation>(
          prefix + "identity/token/refresh",
          post({
            token: current?.accessToken ?? null,
            refreshToken: saved?.refreshToken ?? current?.refreshToken,
          }),
          tenant,
        );
        return await this.accept(epoch, tenant, {
          accessToken: dto?.token,
          accessTokenExpiresAt: expiry(dto?.token),
          refreshToken: dto?.refreshToken,
          refreshTokenExpiresAt: dto?.refreshTokenExpiryTime,
        });
      } catch (error) {
        if (epoch !== this.epoch) {
          if (saved) return "";
          throw new ApiError(401);
        }
        if (refreshRejected(error)) await this.clear();
        throw error;
      }
    };
    const operation = renew().finally(() => {
      if (this.rotating === operation) this.rotating = undefined;
    });
    this.rotating = operation;
    return operation;
  }

  async access(force = false): Promise<string> {
    if (!this.tokens) throw new ApiError(401);
    if (this.rotating) return this.rotating;
    const remaining = Date.parse(this.tokens.accessTokenExpiresAt) - Date.now();
    return !force && remaining >= 30_000 ? this.tokens.accessToken : this.rotate();
  }

  async request<T>(path: string, options: RequestInit = {}): Promise<T> {
    endpoint(this.origin, path);
    const epoch = this.epoch;
    const bearer = await this.access();
    this.check(epoch);
    try {
      const result = await this.send<T>(path, options, this.tenant, bearer);
      this.check(epoch);
      return result;
    } catch (error) {
      this.check(epoch);
      if (!(error instanceof ApiError) || error.status !== 401 || options.signal?.aborted)
        throw error;
      const replacement =
        this.tokens?.accessToken === bearer ? await this.access(true) : this.tokens?.accessToken;
      this.check(epoch);
      if (!replacement || (options.method ?? "GET").toUpperCase() !== "GET") throw error;
      const result = await this.send<T>(path, options, this.tenant, replacement);
      this.check(epoch);
      return result;
    }
  }

  async bindDevice(expoToken: string): Promise<void> {
    const epoch = this.epoch;
    const bearer = await this.access();
    this.check(epoch);
    await this.send(
      prefix + "identity/mobile-device",
      {
        method: "PUT",
        body: JSON.stringify({ refreshToken: this.tokens?.refreshToken, expoToken }),
      },
      this.tenant,
      bearer,
    );
    this.check(epoch);
  }

  async logout(): Promise<void> {
    const tenant = this.tenant;
    const tokens = this.tokens;
    // Drop local authority synchronously. Any new login will abort an outstanding
    // revocation, whose body and header both belong to the departing identity.
    const erase = this.clear();
    if (!tokens) return erase;
    const revoke = this.send(
      prefix + "identity/mobile-session/logout",
      post({ refreshToken: tokens.refreshToken }),
      tenant,
      tokens.accessToken,
    );
    const [, result] = await Promise.allSettled([erase, revoke]);
    await erase;
    if (result.status === "rejected") throw result.reason;
  }

  async clear() {
    const old = this.controller;
    const signedIn = this.active;
    this.epoch++;
    this.controller = new AbortController();
    this.tokens = this.rotating = undefined;
    this.tenant = "";
    old.abort();
    const erase = this.persist(null);
    if (signedIn) this.changed();
    const results = await Promise.allSettled([erase, this.cleanup()]);
    for (const result of results) {
      if (result.status === "rejected") throw result.reason;
    }
  }
}
