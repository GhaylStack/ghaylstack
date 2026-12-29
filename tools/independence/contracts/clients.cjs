"use strict";

const { readFileSync, writeFileSync } = require("node:fs");
const { resolve } = require("node:path");
const { execFileSync } = require("node:child_process");
const { model } = require("./client-ast.cjs");
const { readRoutes } = require("./client-routes.cjs");
const { readCalls } = require("./client-calls.cjs");

function names(value, prefix = "") {
  if (value === null || typeof value !== "object") return [prefix];
  return Object.keys(value).sort().flatMap(key => names(value[key], prefix ? prefix + "." + key : key));
}

function capture(ts, sources) {
  const ctx = model(ts, sources);
  const routes = readRoutes(ctx);
  const api = readCalls(ctx);
  for (const app of ["admin", "dashboard", "mobile"]) {
    if (!routes.screens.some(screen => screen.app === app)) throw new Error(app + " route inventory empty");
    if (!api.calls.some(call => call.app === app)) throw new Error(app + " integration inventory empty");
  }
  return { ...routes, ...api };
}

function run(checkout, output, dependencyRoot) {
  if (!checkout || !output) throw new Error("Use clients.cjs <checkout> <output.json> [admin-dependency-root]");
  const root = resolve(checkout);
  const ts = require(resolve(dependencyRoot || resolve(root, "clients/admin"), "node_modules/typescript"));
  const read = file => readFileSync(resolve(root, file), "utf8");
  const lock = JSON.parse(read("clients/admin/package-lock.json")).packages["node_modules/typescript"];
  if (ts.version !== lock.version) throw new Error("TypeScript version differs from admin lockfile");
  const paths = execFileSync("git", ["ls-files", "-z", "--", "clients"], { cwd: root, encoding: "utf8" })
    .split("\0").filter(Boolean).sort();
  const sources = new Map(), catalogs = [];
  for (const file of paths) {
    if (/^clients\/(admin|dashboard|mobile)\/(app|src)\/.*\.[jt]sx?$/.test(file)) sources.set(file, read(file));
    if (/^clients\/(admin|dashboard)\/src\/locales\/[^/]+\/.+\.json$/.test(file))
      catalogs.push({ file, keys: names(JSON.parse(read(file))) });
  }
  const result = capture(ts, sources);
  const mobileFiles = paths.filter(file => /^clients\/mobile\/app\/.*\.[jt]sx?$/.test(file));
  writeFileSync(output, JSON.stringify({ typescript: ts.version, ...result, mobileFiles, catalogs }, null, 2) + "\n");
}

if (require.main === module) run(...process.argv.slice(2));
module.exports = { capture };
