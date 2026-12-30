import { readFileSync, statSync } from 'node:fs'
import { dirname, join, relative, resolve, sep } from 'node:path'
import { fileURLToPath } from 'node:url'
import { expect, test } from '@playwright/test'
import ts from 'typescript'
import { catalogNames, entries, staticModules } from './route-inspection'

const src = fileURLToPath(new URL('../../src/', import.meta.url))
const router = join(src, 'routes.tsx')
const routes = entries(readFileSync(router, 'utf8'))
const settings = readFileSync(join(src, 'i18n.ts'), 'utf8')
const eager = catalogNames(settings, 'initial')
const known = catalogNames(settings, 'NAMESPACES')
const requiredPages = [
  'activity',
  'audits',
  'auth/confirm-email',
  'auth/forgot-password',
  'auth/reset-password',
  'catalog/brands',
  'catalog/categories',
  'catalog/product-detail',
  'catalog/products',
  'chat/chat-page',
  'files/my-files',
  'health',
  'identity/group-detail',
  'identity/groups',
  'identity/role-detail',
  'identity/roles',
  'identity/user-detail',
  'identity/users',
  'impersonation-ended',
  'invoice-detail',
  'invoices',
  'login',
  'not-found',
  'organizations/page',
  'overview',
  'reports/reports',
  'settings/api-keys',
  'settings/appearance',
  'settings/branding',
  'settings/notifications',
  'settings/profile',
  'settings/security',
  'settings/settings-layout',
  'subscription',
  'system/sessions',
  'system/trash',
  'tenant-deactivated',
  'tickets/ticket-detail',
  'tickets/tickets',
  'wallet',
  'workflows/page',
]

function isFile(path: string) {
  return statSync(path, { throwIfNoEntry: false })?.isFile() === true
}

function resolveImport(from: string, spec: string) {
  let target: string
  if (spec.startsWith('@/')) target = resolve(src, spec.slice(2))
  else if (spec.startsWith('.')) target = resolve(dirname(from), spec)
  else return undefined

  const base = target.replace(/\.[jt]sx?$/, '')
  const candidates = [
    ...(target.endsWith('.ts') || target.endsWith('.tsx') ? [target] : []),
    base + '.ts',
    base + '.tsx',
    join(base, 'index.ts'),
    join(base, 'index.tsx'),
  ]
  return candidates.find(isFile)
}

function routeModule(spec: string) {
  const file = resolveImport(router, spec)
  if (!file) throw new Error(`Unresolved dashboard route target ${spec}`)
  return file
}

function translationNames(file: string, source: string) {
  const tree = ts.createSourceFile(file, source, ts.ScriptTarget.Latest)
  const names = new Set<string>()

  function collect(node: ts.Expression | undefined, qualified = false) {
    if (!node) return
    if (ts.isArrayLiteralExpression(node)) {
      for (const item of node.elements) collect(item, qualified)
    } else if (ts.isAsExpression(node) || ts.isParenthesizedExpression(node)) {
      collect(node.expression, qualified)
    } else if (ts.isStringLiteralLike(node) || ts.isTemplateExpression(node)) {
      const text = ts.isTemplateExpression(node) ? node.head.text : node.text
      if (!qualified) names.add(text)
      else {
        const match = /^([\w-]+):/.exec(text)
        if (match) names.add(match[1])
      }
    }
  }

  function visit(node: ts.Node) {
    if (ts.isCallExpression(node)) {
      const callee = node.expression
      const name = ts.isIdentifier(callee) ? callee.text
        : ts.isPropertyAccessExpression(callee) ? callee.name.text : undefined
      if (name === 'useTranslation') collect(node.arguments[0])
      if (name === 't') collect(node.arguments[0], true)
    }
    if (ts.isPropertyAssignment(node) &&
        (ts.isIdentifier(node.name) || ts.isStringLiteral(node.name)) && node.name.text === 'ns') {
      collect(node.initializer)
    }
    ts.forEachChild(node, visit)
  }

  visit(tree)
  return names
}

type ModuleInfo = { dependencies: string[], names: Set<string> }
const inspected = new Map<string, ModuleInfo>()

function inspect(file: string) {
  const cached = inspected.get(file)
  if (cached) return cached
  const source = readFileSync(file, 'utf8')
  const dependencies: string[] = []
  for (const spec of staticModules(file, source)) {
    const imported = resolveImport(file, spec)
    if (imported && !/(?:^|[\\/])(?:__tests__|tests)[\\/]|[.](?:test|spec|d)\.tsx?$/.test(relative(src, imported))) {
      dependencies.push(imported)
    }
  }
  const info = { dependencies, names: translationNames(file, source) }
  inspected.set(file, info)
  return info
}

// Cache direct edges only. Each entry point gets its own traversal, even through cycles.
function verifyGraph(entry: string, available: string[]) {
  const seen = new Set<string>()
  const missing: string[] = []
  function visit(file: string) {
    if (seen.has(file)) return
    seen.add(file)
    const { dependencies, names } = inspect(file)
    for (const name of names) {
      if (!available.includes(name)) missing.push(`${relative(src, file)} requires ${name}`)
    }
    dependencies.forEach(visit)
  }
  visit(entry)
  expect(missing).toEqual([])
}

test('startup loads exactly the authentication, common and notification catalogs', () => {
  expect([...eager].sort()).toEqual(['auth', 'common', 'notifications'])
})

test('startup and all of its static imports use only eager catalogs', () => {
  verifyGraph(join(src, 'main.tsx'), eager)
})

test('the router exposes the baseline pages without duplicating a route and target', () => {
  const modules = routes.map(({ spec }) => routeModule(spec))
  const pages = modules.map(file =>
    relative(join(src, 'pages'), file).split(sep).join('/').replace(/\.tsx?$/, '').replace(/\/index$/, ''),
  )
  expect(routes.length).toBeGreaterThanOrEqual(43)
  expect(new Set(modules).size).toBeGreaterThanOrEqual(requiredPages.length)
  expect(requiredPages.filter(page => !pages.includes(page))).toEqual([])
  const pairs = routes.map(({ route }, index) => JSON.stringify([route, modules[index]]))
  expect(new Set(pairs).size).toBe(routes.length)
})

for (const [index, { route, spec, labels }] of routes.entries()) {
  test(`route ${index + 1} — ${route} supplies all catalogs required by ${spec}`, () => {
    const page = routeModule(spec)
    expect(labels.filter(label => !known.includes(label))).toEqual([])
    verifyGraph(page, [...eager, ...labels])
  })
}

test('the command palette can open independently of route catalogs', () => {
  verifyGraph(join(src, 'components/command-palette/command-palette-dialog.tsx'), [...eager, 'commandPalette'])
})

test('each registered or eager namespace is backed by an English file', () => {
  expect(known.length).toBeGreaterThan(0)
  const names = new Set([...known, ...eager])
  expect([...names].filter(name => !isFile(join(src, 'locales/en-US', name + '.json')))).toEqual([])
})
