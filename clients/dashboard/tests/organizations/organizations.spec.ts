import { expect, test } from "@playwright/test";
import { mockJsonResponse } from "../helpers/api-mocks";
import { seedAuthedSession, TEST_USER } from "../helpers/auth-seed";
import { installShellMocks } from "../helpers/shell-mocks";
import { THEME } from "../helpers/tenant-theme";

const id = "00000000-0000-0000-0000-000000000041";
const unit = { id, parentId: null, typeId: "team", name: "Service delivery", arabicName: "تقديم الخدمات",
  code: "OPS", isActive: true, sortOrder: 1, description: null };

test.beforeEach(async ({ page }) => {
  await seedAuthedSession(page, TEST_USER);
  await installShellMocks(page);
});

test("direct routes require a functional permission before loading organization records", async ({ page }) => {
  let requests = 0;
  await page.route("**/api/v1/organizations/**", route => { requests++; return route.fulfill({ json: [] }); });
  await page.goto(`/organizations/units/${id}?culture=en-US`);
  await expect(page.getByText("You do not have access to this page.")).toBeVisible();
  expect(requests).toBe(0);
});

test("a unit viewer cannot open assignment data by entering the grants URL", async ({ page }) => {
  await mockJsonResponse(page, "**/api/v1/identity/permissions", ["Permissions.Organizations.View"]);
  await mockJsonResponse(page, "**/api/v1/organizations/types", []);
  await mockJsonResponse(page, `**/api/v1/organizations/units/${id}`, unit);
  await mockJsonResponse(page, "**/api/v1/organizations/capabilities**", { manageMembers: true, manageGrants: false });
  const calls: string[] = [];
  await page.route("**/api/v1/organizations/units/*/grants**", route => {
    calls.push(route.request().method());
    return route.fulfill({ status: 403 });
  });
  await page.goto(`/organizations/units/${id}/grants?culture=en-US`);
  await expect(page.getByText("You do not have access to this page.")).toBeVisible();
  await expect(page.getByRole("link", { name: "Memberships" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Scoped permissions" })).toHaveCount(0);
  expect(calls).toEqual([]);
});

test("an authorized editor submits the unit type and bilingual names", async ({ page }) => {
  await mockJsonResponse(page, "**/api/v1/identity/permissions", ["Permissions.Organizations.View", "Permissions.Organizations.ManageHierarchy"]);
  await mockJsonResponse(page, "**/api/v1/organizations/capabilities**", { manageRoots: true });
  await mockJsonResponse(page, "**/api/v1/organizations/types", [{ id: "team", name: "Team" }]);
  await mockJsonResponse(page, "**/api/v1/organizations/units/tree", []);
  await page.route("**/api/v1/organizations/units", route => route.fulfill({ json: id }));
  await page.goto("/organizations?culture=en-US");
  await page.getByRole("button", { name: "Add unit", exact: true }).click();
  const dialog = page.getByRole("dialog");
  await dialog.getByRole("textbox", { name: /^Name/ }).fill("Service delivery");
  await dialog.getByLabel("Arabic name").fill("تقديم الخدمات");
  await dialog.getByLabel("Code").fill("OPS");
  const pending = page.waitForRequest(r => r.method() === "POST" && r.url().endsWith("/organizations/units"));
  await dialog.getByRole("button", { name: "Save" }).click();
  expect((await pending).postDataJSON()).toMatchObject({ typeId: "team", name: "Service delivery", arabicName: "تقديم الخدمات", code: "OPS", parentId: null });
  await expect(dialog).toHaveCount(0);
});

for (const arabic of [false, true]) {
  for (const grants of [true, false]) {
    const section = grants ? "grants" : "memberships";
    test(`review ${section} windows and confirm one assignment in ${arabic ? "Arabic" : "English"}`, async ({ page }, testInfo) => {
      await page.setViewportSize({ width: 360, height: 812 });
      await page.addInitScript(mode => localStorage.setItem("GhaylStack.theme", mode), arabic ? "dark" : "light");
      const now = "2030-01-01T00:00:00Z";
      await page.clock.setFixedTime(new Date(now));
      await mockJsonResponse(page, "**/api/v1/identity/permissions", ["Permissions.Organizations.View",
        grants ? "Permissions.Organizations.ManageGrants" : "Permissions.Organizations.ManageMembers"]);
      await mockJsonResponse(page, "**/api/v1/organizations/types", []);
      await mockJsonResponse(page, "**/api/v1/organizations/capabilities**", { manageMembers: !grants, manageGrants: grants });
      await mockJsonResponse(page, `**/api/v1/organizations/units/${id}`, unit);
      const path = `/api/v1/organizations/units/${id}/${section}`;
      const record = (key: string, until: string | null, from = now) => ({
        id: key, userId: "00000000-0000-0000-0000-0000000000" + key,
        validFromUtc: from, validUntilUtc: until,
        ...(grants ? { permission: "Permissions.Workflows.Request", includeDescendants: true } : { isPrimary: true }),
      });
      const closed = grants ? { revokedOnUtc: now } : { endedOnUtc: now };
      const writes: string[] = [];
      await page.route("**" + path, route => route.fulfill({ json: [
        record("01", "2030-01-08T00:00:00Z"),
        record("02", "2030-01-08T00:00:01Z"),
        record("03", now, "2029-12-20T12:00:00Z"),
        record("04", null, "2030-01-01T00:00:01Z"),
        { ...record("05", null), ...closed },
        { ...record("06", "2030-01-02T06:00:00Z"), ...(writes.length ? closed : {}) },
        { ...record("07", null), ...(grants ? { permission: "Permissions.Custom.Export" } : {}) },
      ] }));
      await page.route("**" + path + "/**", route => {
        writes.push(route.request().method() + " " + new URL(route.request().url()).pathname);
        return route.fulfill({ json: id });
      });
      await page.goto(`/organizations/units/${id}/${section}?culture=${arabic ? "ar-OM" : "en-US"}`);
      const rows = page.getByRole("article");
      await expect(rows).toHaveCount(7);
      const picker = page.getByRole("combobox", { name: arabic ? "فترة السريان" : "Effective period" });
      const search = page.getByRole("searchbox");
      if (grants) {
        await search.fill("custom.export");
        await expect(rows).toHaveCount(1);
        await expect(rows).toContainText("Permissions.Custom.Export");
        await search.clear();
      }
      await picker.selectOption("current");
      await expect(rows).toHaveCount(4);
      for (const [filter, key] of [["expired", "03"], ["scheduled", "04"], ["closed", "05"]]) {
        await picker.selectOption(filter);
        await expect(rows).toHaveCount(1);
        await expect(rows).toContainText(record(key, null).userId);
      }
      await expect(rows.getByRole("button")).toHaveCount(0);
      await picker.selectOption("expiring");
      await expect(rows).toHaveCount(2);
      const target = record("06", null).userId;
      await expect(rows.first()).toContainText(target);
      await search.fill("missing");
      await expect(rows).toHaveCount(0);
      await search.fill(target);
      await expect(rows).toHaveCount(1);
      expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true);
      const start = rows.getByRole("button");
      await start.press("Enter");
      const dialog = page.getByRole("dialog");
      await expect(dialog).toContainText(target);
      await expect(dialog).toContainText(arabic ? unit.arabicName : unit.name);
      await expect(dialog.getByRole("button", { name: arabic ? "إلغاء" : "Cancel", exact: true })).toBeFocused();
      await page.screenshot({ path: testInfo.outputPath("assignment.png") });
      await page.keyboard.press("Escape");
      await expect(start).toBeFocused();
      expect(writes).toEqual([]);
      await start.press("Enter");
      const action = grants ? arabic ? "إلغاء المنح" : "Revoke grant" : arabic ? "إنهاء العضوية" : "End membership";
      await dialog.getByRole("button", { name: action, exact: true }).press("Enter");
      await expect(dialog).toHaveCount(0);
      await expect(rows).toHaveCount(0);
      expect(writes).toEqual([`POST ${path}/06/${grants ? "revoke" : "end"}`]);
    });
  }

  test(`tenant palette and scoped navigation in ${arabic ? "Arabic RTL" : "English LTR"}`, async ({ page }) => {
    await mockJsonResponse(page, "**/api/v1/identity/permissions", ["Permissions.Organizations.View", "Permissions.Tenants.ViewTheme"]);
    await mockJsonResponse(page, "**/api/v1/tenants/theme", { ...THEME, isDefault: false,
      lightPalette: { ...THEME.lightPalette, primary: "#456754" }, darkPalette: { ...THEME.darkPalette, primary: "#456754" } });
    await mockJsonResponse(page, "**/api/v1/organizations/types", [{ id: "team", name: "Team", arabicName: "فريق" }]);
    await mockJsonResponse(page, "**/api/v1/organizations/capabilities**", { manageRoots: false, manageMembers: false,
      manageHierarchy: false, manageGrants: false });
    await mockJsonResponse(page, "**/api/v1/organizations/units/tree", [unit]);
    await mockJsonResponse(page, `**/api/v1/organizations/units/${id}`, unit);
    await page.goto("/organizations?culture=" + (arabic ? "ar-OM" : "en-US"));
    await expect(page.locator("html")).toHaveAttribute("dir", arabic ? "rtl" : "ltr");
    await expect.poll(() => page.evaluate(() => getComputedStyle(document.documentElement).getPropertyValue("--primary").trim())).toBe("#456754");
    await page.getByRole("link", { name: arabic ? unit.arabicName : unit.name, exact: true }).click();
    await expect(page.getByRole("heading", { name: arabic ? unit.arabicName : unit.name })).toBeVisible();
    await expect(page.getByRole("link", { name: arabic ? "الصلاحيات المقيّدة" : "Scoped permissions" })).toHaveCount(0);
    await expect(page.getByRole("button", { name: arabic ? "تعديل" : "Edit", exact: true })).toHaveCount(0);
  });
}
