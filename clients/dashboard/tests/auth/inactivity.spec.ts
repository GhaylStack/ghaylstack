import { expect, test, type Page } from "@playwright/test";
import { seedAuthedSession, TEST_USER } from "../helpers/auth-seed";
import { installShellMocks } from "../helpers/shell-mocks";

// Drive the inactivity feature with tiny durations injected via /config.json:
// idle 2s → a 3s warning countdown → auto sign-out. The guard mounts in the
// authenticated AppShell, so any protected page exercises it.
const IDLE_MS = 2_000;
const WARNING_MS = 3_000;

test.beforeEach(async ({ page }) => {
  const start = Date.now();
  await page.clock.install({ time: start });
  await page.clock.pauseAt(start + 60_000);
  await page.route("**/config.json", (route) =>
    route.fulfill({
      status: 200,
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({
        apiBase: "",
        defaultTenant: "root",
        demoMode: false,
        inactivityIdleMs: IDLE_MS,
        inactivityWarningMs: WARNING_MS,
      }),
    }),
  );
  await seedAuthedSession(page, TEST_USER);
  // Defensive catch-all so a stray protected call can't 401→logout and race the
  // idle timer; the specific shell mocks register after this and win.
  await page.route("**/api/v1/**", (route) =>
    route.fulfill({ status: 200, headers: { "Content-Type": "application/json" }, body: "[]" }),
  );
  await installShellMocks(page);
});

async function openWarning(page: Page) {
  await page.goto("/settings/security");
  await expect(page.getByRole("main")).toBeVisible();
  await page.clock.runFor(IDLE_MS + 1_000);
  const stay = page.getByRole("button", { name: "I'm here" });
  await expect(stay).toBeVisible();
  return stay;
}

test.describe("inactivity auto-logout", () => {
  test("shows the warning modal after the idle threshold", async ({ page }) => {
    await openWarning(page);
    await expect(page.getByRole("dialog").getByText("Still there?")).toBeVisible();
  });

  test("'I'm here' dismisses the warning and keeps the session", async ({ page }) => {
    const stay = await openWarning(page);
    await stay.click();

    await expect(page.getByText("Still there?")).toBeHidden();
    await expect(page).not.toHaveURL(/\/login$/);
  });

  test("signs out to /login with a notice when the countdown elapses", async ({ page }) => {
    await openWarning(page);
    await page.clock.runFor(WARNING_MS);

    await expect(page).toHaveURL(/\/login$/);
    // The lazy login route can resolve after the final fake-clock tick.
    await page.clock.resume();
    await expect(page.getByText(/signed out due to inactivity/i)).toBeVisible();
  });
});
