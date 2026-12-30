import { expect, test } from '@playwright/test'
import { readFileSync, statSync } from 'node:fs'
import { extname, join, relative } from 'node:path'
import { fileURLToPath } from 'node:url'
import ts from 'typescript'
import { catalogNames, entries, staticModules } from './route-inspection'

const root = fileURLToPath(new URL('../../src/', import.meta.url))
const i18n = readFileSync(join(root, 'i18n.ts'), 'utf8')
const eager = catalogNames(i18n, 'base')
const known = catalogNames(i18n, 'bundles')
const router = join(root, 'routes.tsx')
const routes = entries(readFileSync(router, 'utf8'))
const requiredPages = [
  'audits/list', 'auth/confirm-email', 'auth/forgot-password', 'auth/reset-password',
  'billing/invoice-detail', 'billing/invoices-list', 'billing/layout', 'billing/plans-list',
  'billing/topups-list', 'health/page', 'impersonation/list', 'notifications/inbox',
  'roles/detail', 'roles/list', 'settings/appearance', 'settings/layout', 'settings/profile',
  'settings/security', 'settings/sessions', 'tenants/detail', 'tenants/list', 'users/detail',
  'users/list', 'webhooks/detail', 'webhooks/list',
]

function localModule(importer: string, spec: string) {
  if (!spec.startsWith('.') && !spec.startsWith('@/')) return
  const { resolvedModule } = ts.resolveModuleName(spec, importer, {
    moduleResolution: ts.ModuleResolutionKind.Bundler,
    paths: { '@/*': [join(root, '*')] },
  }, ts.sys)
  const file = resolvedModule?.resolvedFileName
  if (!file) {
    if (['', '.ts', '.tsx'].includes(extname(spec))) {
      throw new Error(`Cannot resolve ${spec} imported from ${relative(root, importer)}`)
    }
    return
  }
  if (!/\.tsx?$/.test(file) || /\.(test|spec|d)\.tsx?$/.test(file)) return
  if (!/(^|[\\/])(__tests__|tests?)[\\/]/.test(relative(root, file))) return file
}

// Collect literal namespaces without counting comments or string examples as calls.
function usedNamespaces(file: string, source: string) {
  const names = new Set<string>()
  const tree = ts.createSourceFile(file, source, ts.ScriptTarget.Latest)
  const translators = new Set(['t'])
  const hooks = new Set(['useTranslation'])
  // Handle imports and destructuring such as const { t: translate } = useTranslation().
  function aliases(node: ts.Node) {
    if (ts.isImportSpecifier(node) && node.propertyName?.text === 'useTranslation') {
      hooks.add(node.name.text)
    }
    if ((ts.isBindingElement(node) || ts.isImportSpecifier(node)) && node.propertyName &&
        ts.isIdentifier(node.propertyName) && node.propertyName.text === 't' &&
        ts.isIdentifier(node.name)) {
      translators.add(node.name.text)
    }
    ts.forEachChild(node, aliases)
  }
  aliases(tree)

  function literals(value: ts.Expression | undefined, key = false) {
    if (!value) return
    if (ts.isArrayLiteralExpression(value)) {
      value.elements.forEach(element => literals(element, key))
    } else if (ts.isAsExpression(value) || ts.isParenthesizedExpression(value) ||
               ts.isSatisfiesExpression(value)) {
      literals(value.expression, key)
    } else if (ts.isStringLiteralLike(value) || ts.isTemplateExpression(value)) {
      const text = ts.isTemplateExpression(value) ? value.head.text : value.text
      if (!key) names.add(text)
      else if (text.indexOf(':') > 0) names.add(text.slice(0, text.indexOf(':')))
    }
  }

  function visit(node: ts.Node) {
    if (ts.isCallExpression(node)) {
      const target = ts.isPropertyAccessExpression(node.expression)
        ? node.expression.name : node.expression
      if (ts.isIdentifier(target)) {
        if (hooks.has(target.text)) literals(node.arguments[0])
        if (translators.has(target.text)) literals(node.arguments[0], true)
      }
    }
    if (ts.isPropertyAssignment(node) &&
        (ts.isIdentifier(node.name) || ts.isStringLiteral(node.name)) && node.name.text === 'ns') {
      literals(node.initializer)
    }
    if (ts.isJsxAttribute(node) && ts.isIdentifier(node.name) &&
        ['ns', 'i18nKey'].includes(node.name.text)) {
      const value = node.initializer
      const key = node.name.text === 'i18nKey'
      if (value && ts.isStringLiteral(value)) literals(value, key)
      if (value && ts.isJsxExpression(value)) literals(value.expression, key)
    }
    ts.forEachChild(node, visit)
  }
  visit(tree)
  return names
}

const modules = new Map<string, { dependencies: string[], names: Set<string> }>()

function inspect(file: string) {
  const cached = modules.get(file)
  if (cached) return cached
  const text = readFileSync(file, 'utf8')
  const dependencies = staticModules(file, text)
    .map(spec => localModule(file, spec))
    .filter((path): path is string => path !== undefined)
  const result = { dependencies, names: usedNamespaces(file, text) }
  modules.set(file, result)
  return result
}

function missingFrom(entry: string, available: string[]) {
  const provided = new Set(available)
  const missing = []
  // Each route needs its own traversal, including modules cached by earlier routes.
  const reachable = new Set([entry])
  for (const file of reachable) {
    const { dependencies, names } = inspect(file)
    for (const child of dependencies) reachable.add(child)
    for (const name of names) {
      if (!provided.has(name)) missing.push({ file: relative(root, file), name })
    }
  }
  return missing
}

test('startup includes exactly the five shell catalogs', () => {
  expect([...eager].sort()).toEqual(['auth', 'common', 'dashboard', 'nav', 'notifications'])
})

test('the static entry graph can render with just the startup catalogs', () => {
  expect(missingFrom(join(root, 'main.tsx'), eager)).toEqual([])
})

test('every required page is reachable and no page is registered twice on one route', () => {
  const pages = new Set(routes.map(({ spec }) => spec.replace(/^@\/pages\//, '')))
  expect(routes.length).toBeGreaterThanOrEqual(28)
  expect(pages.size).toBeGreaterThanOrEqual(requiredPages.length)
  expect(requiredPages.filter(page => !pages.has(page))).toEqual([])
  const pairs = routes.map(({ route, spec }) => JSON.stringify([route, spec]))
  expect(new Set(pairs).size).toBe(routes.length)
})

for (const [index, { route, spec, labels }] of routes.entries()) {
  test(`route ${index + 1} ${route} loads all translations for ${spec}`, () => {
    const file = localModule(router, spec)
    if (!file) throw new Error(`Unresolved page module ${spec} for ${route}`)
    expect(labels.filter(label => !known.includes(label))).toEqual([])
    expect(missingFrom(file, [...eager, ...labels])).toEqual([])
  })
}

test('the catalog registry is populated and every declared bundle has an English file', () => {
  expect(known.length).toBeGreaterThan(0)
  for (const name of new Set([...known, ...eager])) {
    const file = join(root, 'locales', 'en-US', name + '.json')
    expect(statSync(file).isFile(), name).toBe(true)
  }
})
