import {expect, test} from "@playwright/test";
import {seedAuthedSession, TEST_USER} from "../helpers/auth-seed";
import {installShellMocks} from "../helpers/shell-mocks";
import {mockJsonResponse} from "../helpers/api-mocks";

test("revoking other sessions is cancellable and preserves the current device", async ({page}) => {
  await seedAuthedSession(page, TEST_USER);
  await installShellMocks(page);
  await mockJsonResponse(page, "**/api/v1/identity/permissions", [
    "Permissions.Sessions.View", "Permissions.Sessions.Revoke",
  ]);
  const now = Date.now();
  const sessions = ["workstation", "tablet", "mobile"].map((id, index) => ({
    id, browser: id, isActive: true, isCurrentSession: index === 0,
    createdAt: new Date(now - 900_000).toISOString(),
    lastActivityAt: new Date(now - 15_000).toISOString(),
    expiresAt: new Date(now + 3_600_000).toISOString(),
  }));
  const attempts: Array<{method: string, payload: unknown}> = [];
  await page.route("**/api/v1/identity/sessions/me", route =>
    route.fulfill({json: attempts.length ? sessions.slice(0, 1) : sessions}));
  await page.route("**/api/v1/identity/sessions/revoke-all", route => {
    const request = route.request();
    attempts.push({method: request.method(), payload: request.postDataJSON()});
    return route.fulfill({json: {revokedCount: 2}});
  });
  await page.goto("/settings/security?culture=en-US");
  const name = "Sign out everywhere else";
  const open = page.getByRole("button", {name, exact: true});
  const dialog = page.getByRole("dialog", {name});
  const cancel = dialog.getByRole("button", {name: "Cancel", exact: true});
  await open.click();
  await expect(cancel).toBeFocused();
  await cancel.click();
  await expect(dialog).toHaveCount(0);
  await expect(open).toBeFocused();
  expect(attempts).toEqual([]);
  await open.press("Enter");
  await expect(cancel).toBeFocused();
  await dialog.getByRole("button", {name, exact: true}).press("Enter");
  await expect(dialog).toHaveCount(0);
  await expect(open).toBeDisabled();
  expect(attempts).toEqual([{method: "POST", payload: {exceptSessionId: "workstation"}}]);
});
