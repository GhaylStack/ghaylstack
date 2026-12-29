"use strict";

const { readFileSync, writeFileSync } = require("node:fs");
const { resolve } = require("node:path");
const { execFileSync } = require("node:child_process");

const [checkout, output, dependencyRoot] = process.argv.slice(2);
if (!checkout || !output) throw new Error("Use clients.cjs <checkout> <output.json> [admin-dependency-root]");
const root = resolve(checkout);
const ts = require(resolve(dependencyRoot || resolve(root, "clients/admin"), "node_modules/typescript"));
const read = file => readFileSync(resolve(root, file), "utf8");
const lock = JSON.parse(read("clients/admin/package-lock.json")).packages["node_modules/typescript"];
if (ts.version !== lock.version) throw new Error("TypeScript version differs from admin lockfile");
const paths = execFileSync("git", ["ls-files", "-z", "--", "clients"], { cwd: root, encoding: "utf8" })
  .split("\0").filter(Boolean).sort();

const screens = [];
const mobilePermissions = new Set();
const calls = [];
const catalogs = [];
function visit(node, handle) {
  handle(node);
  ts.forEachChild(node, child => visit(child, handle));
}

function field(node, key) {
  return node && ts.isObjectLiteralExpression(node)
    ? node.properties.find(entry => entry.name?.text === key)?.initializer : undefined;
}

function routeTable(table, app, prefix = "", authenticated = false, inherited = []) {
  if (!ts.isArrayLiteralExpression(table)) throw new Error(app + " dynamic routes require review");
  for (const item of table.elements) {
    if (!ts.isObjectLiteralExpression(item)) throw new Error(app + " unsupported route declaration");
    const element = field(item, "element");
    const path = field(item, "path");
    if (path && !ts.isStringLiteralLike(path)) throw new Error(app + " dynamic path requires review");
    const index = field(item, "index")?.kind === ts.SyntaxKind.TrueKeyword;
    const children = field(item, "children");
    const full = path?.text.startsWith("/") ? path.text : [prefix, path?.text].filter(Boolean).join("/");
    const includes = [...inherited];
    let protectedRoute = authenticated;
    const components = [];
    let redirect = null;
    if (element) visit(element, part => {
      if (!ts.isJsxSelfClosingElement(part) && !ts.isJsxOpeningElement(part)) return;
      const name = part.tagName.getText();
      const attr = key => part.attributes.properties.find(a => a.name?.text === key)?.initializer;
      if (name === "ProtectedRoute") protectedRoute = true;
      else if (name === "RouteGuard") {
        const guard = attr("perms");
        if (!guard) throw new Error("Unrecognized RouteGuard permission declaration");
        const permissions = [];
        visit(guard, expr => {
          if (ts.isPropertyAccessExpression(expr) && !ts.isPropertyAccessExpression(expr.parent))
            permissions.push(expr.getText());
          if (ts.isStringLiteralLike(expr)) permissions.push(expr.text);
        });
        if (!permissions.length) throw new Error("RouteGuard permission expression requires review");
        includes.push(permissions.sort());
      } else if (name === "Navigate") {
        redirect = attr("to")?.text ?? "dynamic";
      } else {
        components.push(name);
      }
    });
    if (path || index) screens.push({
      app, path: "/" + full.replace(/^\/+/, ""), index, protectedRoute,
      components, redirect, guards: includes
    });
    if (children) routeTable(children, app, full, protectedRoute, includes);
  }
}

// Extract only public path patterns. Do not serialize request bodies, header
// values, application configuration or query values into release evidence.
function render(expr, variables, seen = new Set()) {
  if (!expr || seen.has(expr)) return "{}";
  seen = new Set([...seen, expr]);
  if (ts.isStringLiteralLike(expr)) return expr.text;
  if (ts.isTemplateExpression(expr))
    return expr.head.text + expr.templateSpans.map(s => render(s.expression, variables, seen) + s.literal.text).join("");
  if (ts.isBinaryExpression(expr) && expr.operatorToken.kind === ts.SyntaxKind.PlusToken)
    return render(expr.left, variables, seen) + render(expr.right, variables, seen);
  if (ts.isIdentifier(expr) && variables.has(expr.text))
    return render(variables.get(expr.text), variables, seen);
  return "{}";
}

// Require the table to be indexed and its result rendered. Local variable
// names, declaration order and the choice of component alias may vary.
function inspectSections(tree, app) {
  const tables = new Map();
  const indexed = new Map();
  const rendered = new Set();
  visit(tree, part => {
    if (ts.isVariableDeclaration(part) && ts.isIdentifier(part.name) && part.initializer) {
      const init = part.initializer;
      if (ts.isObjectLiteralExpression(init)) tables.set(part.name.text, init);
      if (ts.isElementAccessExpression(init) && ts.isIdentifier(init.expression)) {
        indexed.set(part.name.text, init.expression.text);
      }
    }
    if (ts.isJsxOpeningElement(part) || ts.isJsxSelfClosingElement(part))
      rendered.add(part.tagName.getText());
  });
  const matches = [...rendered].map(alias => tables.get(indexed.get(alias))).filter(Boolean);
  if (matches.length !== 1 || !matches[0].properties.length)
    throw new Error("Review the mobile section dispatcher");
  const keys = new Set();
  for (const entry of matches[0].properties) {
    if (!ts.isPropertyAssignment(entry) || !ts.isIdentifier(entry.initializer)
        || !(ts.isIdentifier(entry.name) || ts.isStringLiteralLike(entry.name))
        || keys.has(entry.name.text)) throw new Error("Review dynamic or duplicate mobile section");
    keys.add(entry.name.text);
    screens.push({ app, path: "/section/" + entry.name.text, components: [entry.initializer.text] });
  }
}

function analyze(file) {
  const app = file.split("/")[1];
  const tree = ts.createSourceFile(file, read(file), ts.ScriptTarget.Latest, true);
  if (tree.parseDiagnostics.length) throw new Error("Syntax error in " + file);
  const literals = new Map();
  visit(tree, node => {
    if (!ts.isVariableDeclaration(node) || !ts.isIdentifier(node.name) || !node.initializer) return;
    if (ts.isSourceFile(node.parent.parent.parent))
      literals.set(node.name.text, node.initializer);
  });
  if (app === "mobile" && file.endsWith("/section/[name].tsx")) inspectSections(tree, app);
  // Record declared permission strings only. Enforcement requires behavioral tests.
  if (app === "mobile" && file.endsWith("/features/shared.tsx")) {
    let map = literals.get("requirements");
    if (map) {
      if (ts.isAsExpression(map)) map = map.expression;
      if (!ts.isObjectLiteralExpression(map)) throw new Error("Review dynamic mobile permissions");
      for (const entry of map.properties) {
        if (!ts.isPropertyAssignment(entry) || !ts.isStringLiteralLike(entry.initializer))
          throw new Error("Review non-literal mobile permission");
        if (entry.initializer.text) mobilePermissions.add(entry.initializer.text);
      }
    }
  }
  visit(tree, node => {
    if (!ts.isCallExpression(node)) return;
    const callee = node.expression.getText();
    const leaf = callee.split(".").at(-1);
    const [first, second] = node.arguments;
    if (callee === "createBrowserRouter") routeTable(first, app);
    if (app === "mobile" && leaf === "can" && first && ts.isStringLiteralLike(first))
      mobilePermissions.add(first.text);
    const mobile = app === "mobile";
    if (!["apiFetch", "fetch"].includes(callee)
        && !(mobile && ["call", "write", "send", "useData", "request"].includes(leaf))) return;
    const verbFirst = mobile && leaf === "write" && first && ts.isStringLiteralLike(first)
      && /^(PUT|POST|PATCH|DELETE)$/.test(first.text);
    let path = render(verbFirst ? second : first, literals).split(/[?#]/, 1)[0];
    if (mobile && ["call", "useData", "write"].includes(leaf)
        && /^\/?(?!api\/|health\/)[a-z][a-z0-9-]*(?:\/|\{|$)/.test(path)) {
      path = "/api/v1/" + path.replace(/^\//, "");
    } else if (mobile && /^[a-z][a-z0-9-]*\//.test(path)) path = "/api/v1/" + path;
    path = path.replace(/^\{\}(?=\/(?:api|health)\/)/, "");
    const resolved = /^\/(?:api|health)\//.test(path);
    if (!resolved) path = "unresolved";
    let method = "GET";
    if (verbFirst) method = first.text;
    else if (second && ts.isStringLiteralLike(second)) method = second.text;
    else if (second && ts.isObjectLiteralExpression(second)) {
      const value = field(second, "method");
      if (value) method = ts.isStringLiteralLike(value) ? value.text : "dynamic";
      else if (second.properties.some(p => p.name?.text === "method" || ts.isSpreadAssignment(p))) method = "dynamic";
    } else if (second) method = "dynamic";
    if (!/^(GET|POST|PUT|PATCH|DELETE|OPTIONS|HEAD)$/.test(method.toUpperCase())) method = "dynamic";
    calls.push({ app, file, helper: leaf, method, path });
  });
}

function names(value, prefix = "") {
  if (value === null || typeof value !== "object") return [prefix];
  return Object.keys(value).sort().flatMap(key => names(value[key], prefix ? prefix + "." + key : key));
}
for (const file of paths) {
  if (/^clients\/(admin|dashboard|mobile)\/(app|src)\/.*\.tsx?$/.test(file)) analyze(file);
  if (/^clients\/(admin|dashboard)\/src\/locales\/[^/]+\/.+\.json$/.test(file))
    catalogs.push({ file, keys: names(JSON.parse(read(file))) });
}
for (const app of ["admin", "dashboard", "mobile"]) {
  if (!screens.some(screen => screen.app === app)) throw new Error(app + " route inventory empty");
  if (!calls.some(call => call.app === app)) throw new Error(app + " integration inventory empty");
}
const mobileFiles = paths.filter(file => /^clients\/mobile\/app\/.*\.tsx$/.test(file));
writeFileSync(output, JSON.stringify({ typescript: ts.version, screens, mobileFiles,
  mobilePermissions: [...mobilePermissions].sort(), calls, catalogs }, null, 2) + "\n");
