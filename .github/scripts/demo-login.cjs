// Only run against a freshly seeded development stack.
const { chromium } = require(require("node:path").resolve("clients/admin/node_modules/playwright"));

async function verify(browser, port) {
  const context = await browser.newContext({ ignoreHTTPSErrors: true, locale: "en-US" });
  const page = await context.newPage();
  await page.goto("http://localhost:" + port);
  await page.locator(".ghayl-auth-demo button").click();
  if (port === 5174) {
    await page.locator("nav button").filter({ hasText: /acme/i }).click();
  }
  const issued = page.waitForResponse(response =>
    response.url().includes("/identity/token/issue") && response.request().method() === "POST");
  await page.locator("button").filter({ hasText: "@" }).first().click();
  if (!(await issued).ok()) throw new Error("Demo login failed");
  await page.waitForURL(url => !url.pathname.includes("login"));
  await context.close();
  console.log("Demo login passed on port " + port);
}

(async () => {
  const browser = await chromium.launch();
  try {
    for (const port of [5173, 5174]) await verify(browser, port);
  } finally {
    await browser.close();
  }
})().catch(() => {
  console.error("Demo login did not reach the signed-in page");
  process.exitCode = 1;
});
