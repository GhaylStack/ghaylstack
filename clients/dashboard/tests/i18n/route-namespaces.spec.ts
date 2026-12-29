import { existsSync, readdirSync, readFileSync, statSync } from "node:fs";
import path from "node:path";
import { expect, test } from "@playwright/test";
import { catalogNames, entries, staticModules } from "./route-inspection";

// Route-only translation catalogs are not in the main bundle: src/i18n.ts loads them when a route
// that lists them in the route descriptor is opened. A page, or a
// component it imports, that uses a namespace its route doesn't list renders guessed labels.
// This walks each lazy target's static import graph and fails on any namespace it uses that
// isn't loaded by the time it renders.
const src = path.resolve(process.cwd(), "src");

const read = (file: string) => readFileSync(file, "utf8");

const files = new Map<string, string>();
(function walk(dir: string) {
  for (const name of readdirSync(dir)) {
    const full = path.join(dir, name);
    if (statSync(full).isDirectory()) walk(full);
    else if (/\.tsx?$/.test(name) && !/\.(test|spec)\./.test(name)) files.set(full, read(full));
  }
})(src);

function resolve(spec: string, from: string): string | undefined {
  let base: string;
  if (spec.startsWith("@/")) base = path.join(src, spec.slice(2));
  else if (spec.startsWith(".")) base = path.join(path.dirname(from), spec);
  else return undefined;
  for (const ext of [".tsx", ".ts", "/index.tsx", "/index.ts", ""]) {
    const candidate = path.normalize(base + ext);
    if (files.has(candidate)) return candidate;
  }
  return undefined;
}

const NAMESPACE_USE = [
  /useTranslation\(\s*["']([A-Za-z]+)["']/g,
  /useTranslation\(\s*\[([^\]]*)\]/g,
  /\bns:\s*["']([A-Za-z]+)["']/g,
  /\bt\(\s*["'`]([A-Za-z]+):/g,
];

function staticImports(file: string): string[] {
  const targets = staticModules(file, files.get(file)!).map((entry) => resolve(entry, file));
  return targets.filter((value): value is string => Boolean(value));
}

function closure(start: string): Set<string> {
  const seen = new Set<string>();
  const stack = [start];
  while (stack.length) {
    const next = stack.pop()!;
    if (seen.has(next)) continue;
    seen.add(next);
    stack.push(...staticImports(next));
  }
  return seen;
}

function namespacesUsed(modules: Iterable<string>): Map<string, string> {
  const used = new Map<string, string>(); // namespace -> first module using it
  for (const file of modules) {
    for (const rx of NAMESPACE_USE) {
      for (const m of files.get(file)!.matchAll(rx)) {
        for (const ns of m[1].match(/[A-Za-z]+/g) ?? []) {
          if (!used.has(ns)) used.set(ns, path.relative(src, file));
        }
      }
    }
  }
  return used;
}

const i18nSource = read(path.join(src, "i18n.ts"));
const EAGER = new Set(catalogNames(i18nSource, "initial"));
const known = catalogNames(i18nSource, "NAMESPACES");
const routes = entries(read(path.join(src, "routes.tsx")));
const baselinePages = [
  "@/pages/activity",
  "@/pages/audits",
  "@/pages/auth/confirm-email",
  "@/pages/auth/forgot-password",
  "@/pages/auth/reset-password",
  "@/pages/catalog/brands",
  "@/pages/catalog/categories",
  "@/pages/catalog/product-detail",
  "@/pages/catalog/products",
  "@/pages/chat/chat-page",
  "@/pages/files/my-files",
  "@/pages/health",
  "@/pages/identity/group-detail",
  "@/pages/identity/groups",
  "@/pages/identity/role-detail",
  "@/pages/identity/roles",
  "@/pages/identity/user-detail",
  "@/pages/identity/users",
  "@/pages/impersonation-ended",
  "@/pages/invoice-detail",
  "@/pages/invoices",
  "@/pages/login",
  "@/pages/not-found",
  "@/pages/organizations/page",
  "@/pages/overview",
  "@/pages/reports/reports",
  "@/pages/settings/api-keys",
  "@/pages/settings/appearance",
  "@/pages/settings/branding",
  "@/pages/settings/notifications",
  "@/pages/settings/profile",
  "@/pages/settings/security",
  "@/pages/settings/settings-layout",
  "@/pages/subscription",
  "@/pages/system/sessions",
  "@/pages/system/trash",
  "@/pages/tenant-deactivated",
  "@/pages/tickets/ticket-detail",
  "@/pages/tickets/tickets",
  "@/pages/wallet",
  "@/pages/workflows/page",
];
const initial = closure(path.join(src, "main.tsx"));

test.describe("route translation namespaces", () => {
  test("the eager namespace list was found", () => {
    expect([...EAGER].sort()).toEqual(["auth", "common", "notifications"]);
  });

  test("the app shell only uses eager namespaces", () => {
    const lazyInShell = [...namespacesUsed(initial)].filter(([ns]) => !EAGER.has(ns));
    expect(lazyInShell).toEqual([]);
  });

  test("all baseline pages remain discoverable in the router", () => {
    const discovered = new Set(routes.map(({ spec }) => spec));
    expect(baselinePages.filter((name) => !discovered.has(name))).toEqual([]);
    expect(discovered.size).toBeGreaterThanOrEqual(baselinePages.length);
    expect(new Set(routes.map(({ route, spec }) => route + "|" + spec)).size).toBe(routes.length);
  });

  const seen = new Set<string>();
  for (const { spec, route, labels } of routes) {
    const suffix = seen.has(spec) ? " for " + route : "";
    seen.add(spec);
    test(spec + " lists every namespace it uses" + suffix, () => {
      const page = resolve(spec, path.join(src, "routes.tsx"));
      expect(page, `cannot resolve ${spec}`).toBeTruthy();
      const declared = new Set(labels);
      expect(labels.filter((ns) => !known.includes(ns))).toEqual([]);
      const missing = [...namespacesUsed(closure(page!))]
        .filter(([ns]) => !EAGER.has(ns) && !declared.has(ns))
        .map(([ns, file]) => `${ns} (used in ${file})`);
      expect(missing).toEqual([]);
    });
  }

  // Not a route: command-palette.tsx loads the dialog and the commandPalette catalog together.
  test("the command palette dialog only uses commandPalette and eager namespaces", () => {
    const dialog = path.join(src, "components", "command-palette", "command-palette-dialog.tsx");
    const missing = [...namespacesUsed(closure(dialog))]
      .filter(([ns]) => !EAGER.has(ns) && ns !== "commandPalette")
      .map(([ns, file]) => `${ns} (used in ${file})`);
    expect(missing).toEqual([]);
  });

  test("every lazy catalog file exists", () => {
    expect(known.length).toBeGreaterThan(0);
    for (const ns of new Set([...EAGER, ...known])) {
      expect(existsSync(path.join(src, "locales", "en-US", ns + ".json")), ns).toBe(true);
    }
  });
});
