import { expect, test } from "@playwright/test";

test("another tab clears private queries on identity changes but not token rotation", async ({ context, page }) => {
  test.setTimeout(120_000);
  const key = "GhaylStack.dashboard.accessToken";
  const token = (tenant: string, nonce: number, actor?: string) => {
    const claims = { sub: "same-user", tenant, nonce, act_sub: actor, exp: Math.floor(Date.now() / 1000) + 600 };
    return "e30." + Buffer.from(JSON.stringify(claims)).toString("base64url") + ".fixture";
  };
  await context.route("**/config.json", (route) => route.fulfill({ json: { apiBase: "", defaultTenant: "root" } }));
  await context.route("**/api/v1/**", (route) => route.fulfill({ json: [] }));
  await context.route("**/peer-fixture", (route) => route.fulfill({ contentType: "text/html", body: "<body></body>" }));
  const peer = await context.newPage();
  await peer.goto("/peer-fixture");
  const change = (value: string | null) =>
    peer.evaluate(({ k, v }) => {
      if (v === null) localStorage.removeItem(k);
      else localStorage.setItem(k, v);
    }, { k: key, v: value });
  await change(token("first", 1));
  let profile = "PriorProfile";
  let release!: () => void;
  const pending = new Promise<void>((resolve) => { release = resolve; });
  await context.route("**/api/v1/identity/profile", async (route) => {
    if (profile === "NextProfile") await pending;
    await route.fulfill({ json: { id: "same-user", firstName: profile, lastName: "Fixture", email: profile + "@example.test" } });
  });
  await page.goto("/settings/profile", { waitUntil: "commit" });

  // Read the same singleton used by the mounted application in the Vite test server.
  const cache = (seed: boolean) =>
    page.evaluate(async (write) => {
      const modulePath = "/src/lib/query-client.ts";
      const { queryClient } = await import(modulePath);
      const query = ["private-peer-probe"];
      if (write) queryClient.setQueryData(query, "private");
      return queryClient.getQueryData(query) ?? null;
    }, seed);
  const prior = page.getByText(/PriorProfile/).or(page.locator('input[value*="PriorProfile"]'));
  await expect(prior.first()).toBeVisible({ timeout: 60_000 });
  await cache(true);
  await page.evaluate(() => {
    window.addEventListener("storage", () => document.documentElement.setAttribute("data-peer-event", "seen"), { once: true });
  });
  await change(token("first", 2));
  await expect(page.locator("html")).toHaveAttribute("data-peer-event", "seen");
  expect(await cache(false)).toBe("private");
  profile = "NextProfile";
  try {
    await change(token("second", 3));
    await expect.poll(() => cache(false)).toBeNull();
    await expect(prior).toHaveCount(0);
  } finally {
    release();
  }
  await expect(page.getByText(/NextProfile/).or(page.locator('input[value*="NextProfile"]')).first()).toBeVisible();
  await cache(true);
  await change(token("second", 4, "operator"));
  await expect.poll(() => cache(false)).toBeNull();
  await cache(true);
  await change(null);
  await expect.poll(() => cache(false)).toBeNull();
  await expect(page).toHaveURL(/\/login/);
});
