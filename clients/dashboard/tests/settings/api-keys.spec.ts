import { readFileSync } from "node:fs";
import path from "node:path";
import { expect, test } from "@playwright/test";
import { installShellMocks } from "../helpers/shell-mocks";
import { seedAuthedSession, TEST_USER } from "../helpers/auth-seed";

// The API-keys backend (/api/v1/identity/api-keys) isn't built yet — the
// page renders an honest "coming soon" state so existing nav-links don't
// 404. There's no list/create/regenerate/delete to exercise. Specs assert
// the placeholder copy + the "View roadmap" affordance instead.
test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER);
  await installShellMocks(page);
});

test.describe("settings/api-keys — placeholder", () => {
  test("renders the API keys section and the placeholder copy", async ({ page }) => {
    await page.goto("/settings/api-keys");

    // "API keys" also appears in the page masthead (<h1>) and the sidebar
    // nav — match the section <h3> exactly so the assertion is unambiguous.
    await expect(
      page.getByRole("heading", { name: "API keys", exact: true }),
    ).toBeVisible();
    await expect(
      page.getByRole("heading", { name: /api keys aren't available yet/i }),
    ).toBeVisible();
    await expect(
      page.getByText(/personal access tokens and service-to-service api keys/i),
    ).toBeVisible();
  });

  test("exposes a 'View roadmap' button", async ({ page }) => {
    await page.goto("/settings/api-keys");

    await expect(page.getByRole("button", { name: /view roadmap/i })).toBeVisible();
  });

  for (const [culture, locale, caption] of [
    ["en-US", "en", "View roadmap"],
    ["ar-OM", "ar", "عرض خارطة الطريق"],
  ] as const) {
    test("View roadmap opens the project document in " + culture, async ({ page, context }) => {
      const url = "https://github.com/GhaylStack/ghaylstack/blob/main/docs/" + locale + "/roadmap.md";
      const file = path.resolve(process.cwd(), "../../docs", locale, "roadmap.md");
      const title = readFileSync(file, "utf8").split(/\r?\n/)[0];
      expect(title).toMatch(/^# .+/);
      // Resolve the real document locally. The target and HTTP navigation must still agree.
      await context.route("https://github.com/**", async (route) => {
        if (route.request().url() !== url) return route.abort();
        await route.fulfill({ path: file, contentType: "text/plain; charset=utf-8" });
      });
      await page.goto("/settings/api-keys?culture=" + culture);
      const popupPromise = context.waitForEvent("page");
      await page.getByRole("button", { name: caption, exact: true }).click();
      const popup = await popupPromise;
      await expect(popup).toHaveURL(url);
      await expect(popup.locator("body")).toContainText(title);
      expect(await popup.evaluate(() => window.opener === null)).toBe(true);
      await popup.close();
    });
  }
});
