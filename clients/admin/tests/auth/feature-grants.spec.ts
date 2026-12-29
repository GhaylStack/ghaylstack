import { expect, test } from "@playwright/test";
import { seedAuthedSession, TEST_USER } from "../helpers/auth-seed";
import { ADMIN_PERMS, installAdminShellMocks } from "../helpers/shell-mocks";
import { mockJsonResponse } from "../helpers/api-mocks";

test("profile data remains readable without granting any file operations", async ({ page }) => {
  const grants = ADMIN_PERMS.filter((key) => !key.startsWith("Permissions.Files."));
  await seedAuthedSession(page, { ...TEST_USER, permissions: grants });
  await installAdminShellMocks(page, grants);
  const calls: string[] = [];
  page.on("request", (req) => {
    if (req.url().includes("/api/v1/files/") || req.url().includes("/profile/image")) calls.push(req.method());
  });
  await page.goto("/settings/profile");
  await expect(page.getByRole("main").getByLabel(/^Username/)).toBeVisible();
  await expect(page.locator('input[type="file"]')).toHaveCount(0);
  expect(calls).toEqual([]);
});

test("no inbox or unread count is requested when the server does not grant access", async ({ page }) => {
  const grants = ADMIN_PERMS.filter((key) => !key.startsWith("Permissions.Notifications."));
  await seedAuthedSession(page, { ...TEST_USER, permissions: [...grants, "Permissions.Notifications.Inbox.View"] });
  await installAdminShellMocks(page, grants);
  const requests: string[] = [];
  page.on("request", (request) => {
    if (request.url().includes("/api/v1/notifications")) requests.push(request.method());
  });
  await page.goto("/notifications");
  await expect(page.getByRole("main").getByText("Permissions.Notifications.Inbox.View", { exact: true })).toBeVisible();
  expect(requests).toEqual([]);
});

test("read-only inbox omits mark-read actions", async ({ page }) => {
  const grants = [...ADMIN_PERMS.filter((key) => !key.startsWith("Permissions.Notifications.")),
    "Permissions.Notifications.Inbox.View"];
  await seedAuthedSession(page, { ...TEST_USER, permissions: grants });
  await installAdminShellMocks(page, grants);
  await mockJsonResponse(page, "**/api/v1/notifications**", []);
  await mockJsonResponse(page, "**/api/v1/notifications/unread-count**", 0);
  await page.goto("/notifications");
  const main = page.getByRole("main");
  await expect(main.getByRole("heading", { name: "Notifications", exact: true })).toBeVisible();
  await expect(main.getByRole("button", { name: /mark all read/i })).toHaveCount(0);
});

test("an unavailable permission service cannot activate stored rights", async ({ page }) => {
  const stored = [...ADMIN_PERMS, "Permissions.Notifications.Inbox.View"];
  await seedAuthedSession(page, { ...TEST_USER, permissions: stored });
  await installAdminShellMocks(page, stored);
  const urls: string[] = [];
  page.on("request", (request) => {
    if (request.url().includes("/api/v1/notifications")) urls.push(request.url());
  });
  let lookups = 0;
  await page.route("**/api/v1/identity/permissions", (route) => {
    lookups++;
    return route.fulfill({ status: 503 });
  });
  await page.goto("/notifications");
  await expect(page.getByRole("main").getByText("Permissions.Notifications.Inbox.View", { exact: true })).toBeVisible();
  expect(lookups).toBeGreaterThan(0);
  expect(urls).toEqual([]);
});
