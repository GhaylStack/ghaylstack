import { execFileSync } from "node:child_process";
import { readFileSync } from "node:fs";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const root = fileURLToPath(new URL("../../", import.meta.url));
const read = path => readFileSync(root + path, "utf8");
const install = process.argv.includes("--install-chromium");
if (process.argv.slice(2).some(arg => !["--install-chromium", "--skip-docker"].includes(arg))) {
  console.error("Usage: node src/Tools/check-dev.mjs [--install-chromium] [--skip-docker]");
  process.exit(2);
}

async function check(name, action, hint) {
  try {
    console.log("[OK]", name, await action());
    return true;
  } catch (error) {
    console.error("[FAIL]", name, error.message.split("\n")[0], "\n ", hint);
    process.exitCode = 1;
    return false;
  }
}

function version(command, args) {
  return execFileSync(command, args, {
    cwd: root, encoding: "utf8", timeout: 15000, stdio: ["ignore", "pipe", "pipe"],
  }).trim();
}

await check("Node.js", () => {
  const [major, minor] = process.versions.node.split(".").map(Number);
  const supported = (major === 20 && minor >= 19) || (major === 22 && minor >= 13) || major > 22;
  if (!supported) throw new Error(process.version);
  return process.version;
}, "Use Node.js 22.13+ or 20.19+ within the 20.x line.");
await check(".NET SDK", () => {
  // The CLI applies global.json (including its roll-forward policy) in the repository root.
  const sdk = version("dotnet", ["--version"]);
  if (!sdk.startsWith("11.")) throw new Error(sdk);
  return sdk;
}, "Install the .NET 11 SDK specified in global.json.");
if (process.argv.includes("--skip-docker")) {
  console.log("[SKIP] Docker (integration tests require Linux containers)");
} else {
  await check("Docker", () => {
    const os = version("docker", ["version", "--format", "{{.Server.Os}}"]);
    if (os !== "linux") throw new Error("Expected Linux containers.");
    return os;
  }, "Start a Linux container engine and verify docker version.");
}

if (process.platform === "win32" && process.env.PATH?.length >= 8191) {
  console.warn("[WARN] PATH exceeds the cmd.exe limit. Shorten PATH in this terminal if npm cannot find tsc or eslint.");
}

const pinned = read("src/Directory.Packages.props").match(/Include="Microsoft\.Playwright"\s+Version="([^"]+)"/)?.[1];
let adminReady = false;
for (const client of ["admin", "dashboard"]) {
  const dir = "clients/" + client;
  const ready = await check(dir, () => {
    const lock = JSON.parse(read(dir + "/package-lock.json")).packages;
    for (const dependency of ["typescript", "vite", "eslint", "@playwright/test", "playwright", "playwright-core"]) {
      const path = "node_modules/" + dependency;
      const actual = JSON.parse(read(dir + "/" + path + "/package.json")).version;
      if (actual !== lock[path]?.version) throw new Error(dependency + " differs from package-lock.json");
      if (dependency.includes("playwright") && actual !== pinned) {
        throw new Error("Playwright " + actual + " differs from Microsoft.Playwright " + pinned);
      }
    }
    return "Playwright " + pinned;
  }, "Run npm ci --prefix " + dir + " and verify the Playwright versions.");
  if (client === "admin") adminReady = ready;
}

if (!adminReady) process.exit(1);
const admin = createRequire(root + "clients/admin/package.json");
if (install) {
  const installed = await check("Browser installation", () => {
    execFileSync(process.execPath, [root + "clients/admin/node_modules/playwright/cli.js", "install", "chromium"], {
      cwd: root, stdio: "inherit", env: { ...process.env, PLAYWRIGHT_SKIP_BROWSER_GC: "1" },
    });
    return "complete";
  }, "Check network access and Playwright cache permissions.");
  if (!installed) process.exit(1);
}

// The UI runner defaults to headless shell. SharedChromium uses the full, sandboxed channel.
for (const pdf of [false, true]) {
  await check(pdf ? "Chromium PDF" : "Chromium UI", async () => {
    const browser = await admin("playwright").chromium.launch(
      pdf ? { channel: "chromium", chromiumSandbox: true } : {}
    );
    try {
      if (pdf) {
        const page = await browser.newPage();
        await page.setContent("<p>GhaylStack</p>");
        if (!(await page.pdf()).toString("ascii", 0, 5).startsWith("%PDF-")) {
          throw new Error("Missing PDF signature");
        }
      }
      return browser.version();
    } finally {
      await browser.close();
    }
  }, "Run node src/Tools/check-dev.mjs --install-chromium. On Linux verify OS dependencies and sandbox support.");
}
