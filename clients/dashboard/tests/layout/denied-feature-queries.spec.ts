import { expect, test } from "@playwright/test";
import { seedAuthedSession, TEST_USER } from "../helpers/auth-seed";
import { installShellMocks } from "../helpers/shell-mocks";
import { mockJsonResponse } from "../helpers/api-mocks";

const restricted = [
  ["/files", "/files/"],
  ["/catalog/brands", "/catalog/brands"],
  ["/catalog/categories", "/catalog/categories"],
  ["/catalog/products", "/catalog/products"],
  ["/identity/users", "/identity/users"],
  ["/identity/roles", "/identity/roles"],
  ["/identity/groups", "/identity/groups"],
  ["/tickets", "/tickets"],
  ["/system/audits", "/audits"],
  ["/system/sessions", "/identity/sessions"],
] as const;

for (const [path, endpoint] of restricted) {
  test("an account without grants cannot query " + path, async ({ page }) => {
    await seedAuthedSession(page, TEST_USER);
    await installShellMocks(page);
    await mockJsonResponse(page, "**/api/v1/identity/permissions", []);
    const urls: string[] = [];
    page.on("request", (request) => {
      if (new URL(request.url()).pathname.startsWith("/api/v1" + endpoint)) urls.push(request.url());
    });
    await page.goto(path);
    await expect(page.getByRole("main").getByRole("alert").filter({ hasText: "403" })).toBeVisible();
    expect(urls).toEqual([]);
  });
}
