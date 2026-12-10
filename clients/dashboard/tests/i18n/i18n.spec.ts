import { expect, test } from "@playwright/test";
import { seedAuthedSession, TEST_USER } from "../helpers/auth-seed";
import { installShellMocks } from "../helpers/shell-mocks";

// These specs cover Task 8 (i18n bootstrap) + Task 9 (Accept-Language header).
// Any authenticated route renders the AppShell + Topbar; the Topbar's profile
// menu button is a stable "the app mounted" signal. main.tsx awaits initI18n()
// before mounting React, so a boot failure there would leave nothing to find.

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER);
  await installShellMocks(page);
});

test.describe("i18n", () => {
  test.describe("unsupported preferences", () => {
    test.use({ locale: "pt-BR" });

    for (const [defaultLanguage, expected, direction] of [
      ["ar", "ar-OM", "rtl"],
      ["pt-BR", "en-US", "ltr"],
    ] as const) {
      test(`falls back to ${expected} without rewriting the stored profile`, async ({ page }) => {
        const writes: string[] = [];
        const legacyCatalogs: string[] = [];
        page.on("request", (request) => {
          if (/\/(src\/locales\/pt-BR|assets\/pt-BR-)/.test(request.url())) {
            legacyCatalogs.push(request.url());
          }
        });
        await page.addInitScript(() => localStorage.setItem("GhaylStack.dashboard.lng", "pt-BR"));
        await page.route("**/config.json", async (route) => {
          const response = await route.fetch();
          const config = await response.json();
          await route.fulfill({
            response,
            json: { ...config, defaultLanguage, showPortugueseLanguage: true },
          });
        });
        await page.route("**/api/v1/identity/profile", async (route) => {
          if (route.request().method() !== "GET") writes.push(route.request().method());
          await route.fulfill({ json: { ...TEST_USER, locale: "pt-BR" } });
        });
        const profile = page.waitForResponse("**/api/v1/identity/profile");
        await page.goto("/?culture=pt-BR");
        const headers = await (await profile).request().allHeaders();
        expect(headers["accept-language"]).toBe(expected);
        await page.getByRole("button", { name: /open profile menu|فتح قائمة الملف الشخصي/i }).click();
        await expect(page.locator("html")).toHaveAttribute("lang", expected);
        await expect(page.locator("html")).toHaveAttribute("dir", direction);
        await expect(page.getByRole("menuitem", { name: "العربية (عُمان)" })).toBeVisible();
        await expect(page.getByRole("menuitem", { name: "English (US)" })).toBeVisible();
        await expect(page.getByRole("menuitem", { name: /Português/ })).toHaveCount(0);
        expect(writes).toEqual([]);
        expect(legacyCatalogs).toEqual([]);
      });
    }
  });

  test("app boots with i18n initialized", async ({ page }) => {
    await page.goto("/");

    // The Topbar (which consumes the i18n instance for the profile-locale sync)
    // rendered → initI18n() resolved and React mounted.
    await expect(
      page.getByRole("button", { name: /open profile menu/i }),
    ).toBeVisible({ timeout: 10_000 });
  });

  test("apiFetch sends Accept-Language matching the active locale", async ({ page }) => {
    // Registered AFTER installShellMocks so this handler wins (LIFO). Return a
    // profile whose locale matches the default active locale so the sync effect
    // does not switch languages.
    await page.route("**/api/v1/identity/profile", async (route) => {
      if (route.request().method() !== "GET") {
        await route.fallback();
        return;
      }
      await route.fulfill({
        status: 200,
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          id: "u-test-1",
          isActive: true,
          emailConfirmed: true,
          locale: "en-US",
        }),
      });
    });

    const profileReq = page.waitForRequest(
      (r) => r.url().includes("/api/v1/identity/profile") && r.method() === "GET",
      { timeout: 10_000 },
    );
    await page.goto("/");

    // Read the header straight off the resolved request. Capturing it into a
    // variable from inside the route handler races: waitForRequest fires on
    // dispatch, before the handler has run.
    const headers = await (await profileReq).allHeaders();
    expect(headers["accept-language"]).toBe("en-US");
  });

  test("apiFetch sends Accept-Language: ar-OM once the locale is Arabic", async ({ page }) => {
    // Boot the app in Arabic via the ?culture querystring — the i18n detector gives
    // querystring top priority (order: ["querystring", ...]), so the active locale is ar-OM
    // before the first apiFetch runs. A hardcoded "en-US" in apiFetch would fail this.

    // Return a profile whose locale already matches ar-OM so the topbar's sync effect does not
    // switch the language back.
    await page.route("**/api/v1/identity/profile", async (route) => {
      if (route.request().method() !== "GET") {
        await route.fallback();
        return;
      }
      await route.fulfill({
        status: 200,
        headers: { "Content-Type": "application/json" },
        body: JSON.stringify({
          id: "u-test-1",
          isActive: true,
          emailConfirmed: true,
          locale: "ar-OM",
        }),
      });
    });

    const profileReq = page.waitForRequest(
      (r) => r.url().includes("/api/v1/identity/profile") && r.method() === "GET",
      { timeout: 10_000 },
    );
    await page.goto("/?culture=ar-OM");

    // Read the header off the resolved request, not a handler-captured variable
    // (see the en-US case above).
    const headers = await (await profileReq).allHeaders();
    expect(headers["accept-language"]).toBe("ar-OM");
  });
});
