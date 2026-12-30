import assert from "node:assert/strict";
import test from "node:test";
import { ApiError, Session, apiOrigin, refreshRejected } from "../src/session.ts";

const origin = "https://example.invalid";
const later = () => new Date(Date.now() + 3600_000).toISOString();
const reply = (data, status = 200) => Response.json(data, { status });
const issue = () => ({
  accessToken: crypto.randomUUID(),
  refreshToken: crypto.randomUUID(),
  accessTokenExpiresAt: later(),
  refreshTokenExpiresAt: later(),
});
function renewal() {
  const claims = btoa(JSON.stringify({ exp: Math.floor(Date.now() / 1000) + 600 }));
  return {
    token: "a." + claims + ".b",
    refreshToken: crypto.randomUUID(),
    refreshTokenExpiryTime: later(),
  };
}

function setup() {
  const state = {
    saved: null,
    removals: 0,
    changes: 0,
    calls: [],
    serve: () => {
      throw new Error("Unexpected transport");
    },
  };
  state.vault = {
    async read() {
      return state.saved;
    },
    async write(value) {
      state.saved = value;
    },
  };
  state.session = new Session(
    origin,
    state.vault,
    async () => {
      state.removals++;
    },
    async (url, options) => {
      assert.equal(options.redirect, "error");
      assert.equal(options.credentials, "omit");
      const request = {
        ...options,
        path: new URL(url).pathname,
        data: options.body && JSON.parse(options.body),
      };
      state.calls.push(request);
      return state.serve(request);
    },
  );
  state.session.changed = () => state.changes++;
  state.login = async (tenant = "A") => {
    const tokens = issue();
    state.serve = () => reply(tokens);
    await state.session.login(tenant, " a@example.invalid ", crypto.randomUUID());
    return tokens;
  };
  return state;
}

test("configured origins are exact and local HTTP is development only", () => {
  assert.equal(apiOrigin("https://EXAMPLE.invalid:444/", false), origin + ":444");
  for (const host of ["localhost", "127.0.0.1", "[::1]", "10.0.2.2"]) {
    const local = "http://" + host + ":8000";
    assert.equal(apiOrigin(local, true), local);
    assert.throws(() => apiOrigin(local, false));
  }
  for (const value of [
    "https://a@b",
    "https://a/?",
    "https://a/#",
    "https://a/a/..",
    "http://127.1",
    "http://10.0.2.2.example.invalid",
    "http://example.invalid",
    "file:///tmp",
    "",
  ]) {
    assert.throws(() => apiOrigin(value, true));
  }
});

test("a protected resource cannot escape the API prefix or follow a redirect", async () => {
  const s = setup();
  await assert.rejects(s.session.request("/api/v1/list"), { status: 401 });
  await s.login();
  for (const path of [
    "https://other.invalid/api/v1/a",
    "//other.invalid/api/v1/x",
    "/api/v1/../x",
    "/api/v1/%2e%2e/x",
    "/api/v1/..%2Fx",
    "/api/v1/a\\b",
    "/api/v1",
    "/api/v2/x",
  ]) {
    await assert.rejects(s.session.request(path), /Invalid API path/);
  }
  assert.equal(s.calls.length, 1);
  s.serve = () => new Response(null, { status: 307 });
  await assert.rejects(s.session.request("/api/v1/list"), { status: 307 });
});

test("renewal-only storage, localized API headers and challenge feedback", async () => {
  const s = setup();
  const pair = issue();
  const password = "  " + crypto.randomUUID() + "  ";
  s.session.setLanguage("ar");
  s.serve = () => reply({ code: "Identity.TwoFactorRequired", detail: password }, 400);
  await assert.rejects(s.session.login(" A ", " a@example.invalid ", password), {
    code: "Identity.TwoFactorRequired",
    status: 400,
    message: "Request failed",
  });
  assert.equal(s.session.active, false);
  assert.equal(s.saved, null);
  s.serve = () => reply(pair);
  await s.session.login(" A ", " a@example.invalid ", password, "123456");
  const attempt = s.calls[1];
  assert.equal(attempt.headers.get("tenant"), "A");
  assert.equal(attempt.headers.get("authorization"), null);
  assert.equal(attempt.headers.get("x-ghayl-app"), "dashboard");
  for (const { headers } of s.calls) {
    assert.deepEqual([...headers.keys()].filter((key) => key.startsWith("x-")), ["x-ghayl-app"]);
    assert.equal(headers.get("x-ghayl-app"), "dashboard");
    assert.equal(headers.has("authorization"), false);
  }
  assert.equal(attempt.headers.get("accept-language"), "ar");
  assert.deepEqual(attempt.data, { email: "a@example.invalid", password, twoFactorCode: "123456" });
  assert.deepEqual(s.saved, {
    tenant: "A",
    origin,
    refreshToken: pair.refreshToken,
    refreshTokenExpiresAt: pair.refreshTokenExpiresAt,
  });
  s.serve = () => new Response("done");
  s.session.setLanguage("xx");
  assert.equal(
    await s.session.request("/api/v1/tickets", {
      method: "POST",
      headers: { "Idempotency-Key": "1", tenant: "B" },
      body: "{}",
    }),
    "done",
  );
  const write = s.calls.at(-1);
  assert.equal(write.headers.has("x-ghayl-app"), false);
  assert.equal(write.headers.get("authorization"), "Bearer " + pair.accessToken);
  assert.equal(write.headers.get("tenant"), "A");
  assert.equal(write.headers.get("accept-language"), "en");
  assert.equal(write.headers.get("idempotency-key"), "1");
  assert.equal(write.headers.get("content-type"), "application/json");
  s.serve = () => new Response(null, { status: 204 });
  assert.equal(await s.session.request("/api/v1/empty"), undefined);
});

test("no record, stale origin and expired record never go online", async () => {
  for (const stored of [
    null,
    { origin: "https://else.invalid", ...issue() },
    { origin, ...issue(), refreshTokenExpiresAt: new Date(0).toISOString() },
  ]) {
    const s = setup();
    s.saved = stored && { ...stored, tenant: "A" };
    await s.session.restore();
    assert.equal(s.saved, null);
    assert.equal(s.removals, 1);
    assert.equal(s.calls.length, 0);
  }
});

test("a cold outage can be retried but rejected renewals are erased", async () => {
  const s = setup();
  const record = {
    origin,
    tenant: "A",
    refreshToken: crypto.randomUUID(),
    refreshTokenExpiresAt: later(),
  };
  s.saved = record;
  s.serve = () => reply({}, 503);
  await assert.rejects(s.session.restore(), { status: 503 });
  assert.equal(s.saved, record);
  assert.equal(s.session.active, false);
  assert.equal(refreshRejected(new ApiError(503)), false);
  const dto = renewal();
  s.serve = () => reply(dto);
  await s.session.restore();
  assert.deepEqual(s.calls.at(-1).data, { token: null, refreshToken: record.refreshToken });
  assert.equal(s.calls.at(-1).headers.get("tenant"), "A");
  assert.equal(await s.session.access(), dto.token);
  assert.equal(s.calls.length, 2);
  for (const status of [400, 401, 403]) {
    const failed = setup();
    failed.saved = record;
    failed.serve = () => reply({}, status);
    await assert.rejects(failed.session.restore(), refreshRejected);
    assert.equal(failed.saved, null);
    assert.equal(failed.removals, 1);
    assert.equal(failed.session.active, false);
  }
});

test("simultaneous 401s share rotation and only reads replay", async () => {
  const s = setup();
  const pair = await s.login();
  const replacement = renewal();
  s.serve = ({ path, headers, data }) => {
    if (path.endsWith("/refresh")) {
      assert.deepEqual(data, { token: pair.accessToken, refreshToken: pair.refreshToken });
      return reply(replacement);
    }
    return headers.get("authorization") === "Bearer " + replacement.token
      ? reply({ fresh: true })
      : reply({}, 401);
  };
  const calls = await Promise.allSettled([
    s.session.request("/api/v1/read"),
    s.session.request("/api/v1/read", { method: "GET" }),
    s.session.request("/api/v1/write", { method: "POST", body: "{}" }),
  ]);
  assert.equal(calls[0].value.fresh, true);
  assert.equal(calls[1].value.fresh, true);
  assert.equal(calls[2].reason.status, 401);
  assert.equal(s.calls.filter((c) => c.path.endsWith("/refresh")).length, 1);
  assert.equal(s.calls.filter((c) => c.path.endsWith("/write")).length, 1);
  assert.equal(s.saved.refreshToken, replacement.refreshToken);
});

test("old reads and renewal cannot leak across an organization switch", async () => {
  const s = setup();
  await s.login();
  const oldSignal = s.session.signal;
  const waiting = Promise.withResolvers();
  const gate = Promise.withResolvers();
  s.serve = () => {
    waiting.resolve();
    return gate.promise;
  };
  const read = assert.rejects(s.session.request("/api/v1/profile"), { status: 401 });
  await waiting.promise;
  const renew = assert.rejects(s.session.access(true), { status: 401 });
  const current = await s.login("B");
  gate.resolve(reply(renewal()));
  await Promise.all([read, renew]);
  assert.ok(oldSignal.aborted);
  assert.equal(s.saved.tenant, "B");
  assert.equal(await s.session.access(), current.accessToken);
});

test("pending storage writes cannot resurrect a cleared identity", async () => {
  const s = setup();
  const entered = Promise.withResolvers();
  const release = Promise.withResolvers();
  s.vault.write = async (value) => {
    if (value) {
      entered.resolve();
      await release.promise;
    }
    s.saved = value;
  };
  const login = assert.rejects(s.login(), { status: 401 });
  await entered.promise;
  const clear = s.session.clear();
  release.resolve();
  await Promise.all([clear, login]);
  assert.equal(s.saved, null);
  assert.equal(s.session.active, false);
});

test("device binding and offline sign-out use matching bearer and renewal tokens", async () => {
  const s = setup();
  const pair = await s.login();
  const device = crypto.randomUUID();
  s.serve = () => new Response(null, { status: 204 });
  await s.session.bindDevice(device);
  assert.equal(s.calls.at(-1).method, "PUT");
  assert.deepEqual(s.calls.at(-1).data, { refreshToken: pair.refreshToken, expoToken: device });
  const before = s.removals;
  s.serve = () => {
    throw new Error("Offline");
  };
  await assert.rejects(s.session.logout());
  assert.equal(s.calls.at(-1).headers.get("authorization"), "Bearer " + pair.accessToken);
  assert.deepEqual(s.calls.at(-1).data, { refreshToken: pair.refreshToken });
  assert.equal(s.session.active, false);
  assert.equal(s.session.tenant, "");
  assert.equal(s.saved, null);
  assert.equal(s.removals, before + 1);
});

test("the deadline covers a stalled response body even when transport ignores abort", async (t) => {
  const s = setup();
  await s.login();
  t.mock.timers.enable({ apis: ["setTimeout"] });
  const reading = Promise.withResolvers();
  s.serve = () => ({
    ok: true,
    status: 200,
    text() {
      reading.resolve();
      return new Promise(() => {});
    },
  });
  const failed = assert.rejects(s.session.request("/api/v1/tickets"));
  await reading.promise;
  t.mock.timers.tick(20_000);
  await failed;
  assert.ok(s.calls.at(-1).signal.aborted);
});

test("malformed credentials do not become an active session", async () => {
  for (const field of ["accessToken", "refreshToken", "refreshTokenExpiresAt"]) {
    const s = setup();
    s.serve = () => reply({ ...issue(), [field]: " " });
    await assert.rejects(s.session.login("A", "a@example.invalid", crypto.randomUUID()), {
      status: 401,
    });
    assert.equal(s.session.active, false);
    assert.equal(s.saved, null);
  }
});

test("an unreadable saved identity is cleared without contacting the API", async () => {
  const s = setup();
  s.vault.read = async () => {
    throw new ApiError(401);
  };
  await assert.rejects(s.session.restore(), { status: 401 });
  assert.equal(s.removals, 1);
  assert.equal(s.calls.length, 0);
});

test("a deferred restore cannot clear a newer sign-in on a late read failure", async () => {
  const s = setup();
  const wait = Promise.withResolvers();
  const started = Promise.withResolvers();
  s.vault.read = () => {
    started.resolve();
    return wait.promise;
  };
  const restore = s.session.restore();
  await started.promise;
  const second = await s.login("B");
  wait.reject(new Error("Unreadable"));
  await restore;
  assert.equal(await s.session.access(), second.accessToken);
  assert.equal(s.saved.tenant, "B");
});

test("a delayed rejection from cold refresh cannot evict the newer tenant", async () => {
  const s = setup();
  s.saved = {
    origin,
    tenant: "A",
    refreshToken: crypto.randomUUID(),
    refreshTokenExpiresAt: later(),
  };
  const wait = Promise.withResolvers();
  const started = Promise.withResolvers();
  s.serve = () => {
    started.resolve();
    return wait.promise;
  };
  const restore = s.session.restore();
  await started.promise;
  const next = await s.login("B");
  wait.resolve(reply({}, 403));
  await restore;
  assert.equal(s.saved.refreshToken, next.refreshToken);
  assert.equal(s.session.tenant, "B");
});

test("proactive rotation coalesces, preserves a live session on outage and retries", async () => {
  const s = setup();
  const pair = issue();
  pair.accessTokenExpiresAt = new Date(Date.now() + 10_000).toISOString();
  s.serve = () => reply(pair);
  await s.session.login("A", "a@example.invalid", crypto.randomUUID());
  s.serve = () => {
    throw new Error("Offline");
  };
  await assert.rejects(s.session.access());
  assert.ok(s.session.active);
  assert.equal(s.saved.refreshToken, pair.refreshToken);
  const next = renewal();
  s.serve = () => reply(next);
  const tokens = await Promise.all([
    s.session.access(),
    s.session.access(true),
    s.session.access(),
  ]);
  assert.deepEqual(tokens, [next.token, next.token, next.token]);
  assert.equal(s.calls.length, 3);
});

test("a single unauthorized write renews without a second submission", async () => {
  const s = setup();
  await s.login();
  const next = renewal();
  s.serve = ({ path }) =>
    path.endsWith("/refresh") ? reply(next) : reply({ code: "Denied" }, 401);
  await assert.rejects(s.session.request("/api/v1/write", { method: "POST", body: "{}" }), {
    status: 401,
    code: "Denied",
  });
  assert.equal(await s.session.access(), next.token);
  assert.equal(s.calls.length, 3);
});
