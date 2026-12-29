"use strict";

// Interpret the subset of the router DSL used by the supported checkouts.
// A route is an externally visible contract. Never silently drop a route
// because a new factory, loader, spread or conditional cannot be proved.
function readRoutes(ctx) {
  const { ts, files, visit, find, fail, check, only, unwrap, constant, fn, imported, internal, exported, key, text } = ctx;
  const screens = [], screenSources = [], mobilePermissions = new Set(), identities = new Set();
  const navigationPaths = [];
  const routers = new Map(), routeFactories = new Map();
  const array = (input, where) => {
    const literal = unwrap(input);
    check(literal && ts.isArrayLiteralExpression(literal), where, "Expected static list");
    return literal.elements;
  };
  const labels = (node, where) => node ? array(node, where).map(n => text(n, where, "Dynamic namespace")) : [];
  const isTag = n => ts.isJsxSelfClosingElement(n) || ts.isJsxOpeningElement(n);
  const tag = node => imported(node.tagName)?.name ?? key(node.tagName);
  function attr(element, name) {
    const hits = element.attributes.properties.filter(a => key(a.name) === name);
    check(hits.length <= 1 && element.attributes.properties.every(ts.isJsxAttribute), element, "Ambiguous JSX attributes");
    const item = hits[0]?.initializer;
    return item && ts.isJsxExpression(item) ? unwrap(item.expression) : item;
  }
  function perm(node) {
    if (ts.isStringLiteralLike(node)) return node.text;
    const labels = [];
    let cursor = node;
    while (ts.isPropertyAccessExpression(cursor) && !cursor.questionDotToken) {
      labels.unshift(cursor.name.text);
      cursor = cursor.expression;
    }
    const owner = imported(cursor);
    check(labels.length && owner && /Permissions$/.test(owner.name), node, "Dynamic guard permission");
    return [owner.name, ...labels].join(".");
  }
  function bodyValue(callable) {
    check(callable?.body, callable, "Missing static factory body");
    if (!ts.isBlock(callable.body)) return unwrap(callable.body);
    const statements = [];
    function scan(node) {
      if (ts.isFunctionLike(node)) return;
      if (ts.isReturnStatement(node)) statements.push(node);
      else ts.forEachChild(node, scan);
    }
    scan(callable.body);
    const ret = only(statements, callable, "Ambiguous factory return");
    check(ret.parent === callable.body && ret.expression, ret, "Conditional or empty factory return");
    return unwrap(ret.expression);
  }
  function property(object, name) {
    check(ts.isObjectLiteralExpression(object), object, "Expected factory record");
    const field = only(object.properties.filter(p => key(p.name) === name), object, "Missing or duplicate " + name);
    if (ts.isShorthandPropertyAssignment(field)) return field.name;
    check(ts.isPropertyAssignment(field), field, "Unsupported factory member");
    return unwrap(field.initializer);
  }
  function lazyTarget(callable, named, namespaces) {
    if (!callable) throw new Error("Missing import factory");
    check(ts.isArrowFunction(callable) && !callable.parameters.length, callable, "Unsupported import factory");
    let load = bodyValue(callable);
    let member = named;
    if (!member) {
      check(ts.isCallExpression(load) && ts.isPropertyAccessExpression(load.expression)
        && load.expression.name.text === "then", load, "Unsupported named import selection");
      const selector = only(load.arguments, load, "Ambiguous lazy import");
      check(ts.isArrowFunction(selector) && selector.parameters.length === 1, selector, "Unexpected import selector");
      const selection = bodyValue(selector);
      check(ts.isPropertyAccessExpression(selection) && key(selection.expression) === key(selector.parameters[0].name)
        && ts.isIdentifier(selection.expression), selection, "Expected a named component export");
      member = selection.name.text;
      load = load.expression.expression;
    }
    check(ts.isCallExpression(load) && load.expression.kind === ts.SyntaxKind.ImportKeyword
      && load.arguments.length === 1, load, "Expected static import");
    const path = text(load.arguments[0], load, "Dynamic lazy import path");
    return { ...exported(load, internal(load, path), member), namespaces };
  }
  function component(node) {
    check(ts.isIdentifier(node), node, "Unsupported component reference");
    const origin = imported(node);
    if (origin) return exported(node, internal(node, origin.specifier), origin.name);
    const value = constant(node);
    check(value && ts.isCallExpression(value) && key(value.expression) === "lazyNamed"
      && [2, 3].includes(value.arguments.length), node, "Unknown route component");
    const factory = fn(value.expression);
    check(factory && factory.parameters.length >= 2, value, "Missing named import helper");
    const name = key(factory.parameters[1].name);
    only(find(factory, n => ts.isElementAccessExpression(n) && key(n.argumentExpression) === name),
      factory, "Missing named import key");
    const [loader, member, names] = value.arguments;
    return lazyTarget(loader, text(member, value, "Computed component export"), labels(names, value));
  }
  function element(node, row) {
    node = unwrap(node);
    if (ts.isCallExpression(node)) {
      const wrapper = fn(node.expression);
      check(key(node.expression) === "withSuspense" && wrapper && node.arguments.length === 1
        && find(wrapper, part => isTag(part) && tag(part) === "Suspense").length === 1,
      node, "Unsupported route wrapper");
      return element(node.arguments[0], row);
    }
    check(ts.isJsxElement(node) || ts.isJsxSelfClosingElement(node), node, "Dynamic router JSX");
    const opening = ts.isJsxElement(node) ? node.openingElement : node;
    const name = tag(opening);
    const children = (node.children || []).filter(v => !(ts.isJsxText(v) && !v.text.trim()) &&
      !(ts.isJsxExpression(v) && !v.expression));
    if (name === "RouteGuard") {
      component(opening.tagName);
      const permissions = array(attr(opening, "perms"), opening).map(perm).sort();
      check(permissions.length, opening, "Empty explicit route guard");
      row.guards.push(permissions);
      return element(only(children, node, "Expected one guarded element"), row);
    }
    check(children.length === 0, node, "Unsupported nested router JSX");
    if (name === "Navigate") {
      row.redirect = text(attr(opening, "to"), opening, "Dynamic redirect target");
      return;
    }
    if (name === "ProtectedRoute") {
      component(opening.tagName);
      row.protectedRoute = true;
    }
    else row.target = component(opening.tagName);
  }

  function verifyFactory(call) {
    const declaration = fn(call.expression);
    const name = key(call.expression);
    check(declaration && ["screen", "page", "redirect"].includes(name), call, "Unsupported route factory");
    if (routeFactories.has(declaration)) return routeFactories.get(declaration);
    const params = declaration.parameters.map(p => key(p.name));
    const expected = { screen: 4, page: 5, redirect: 2 }[name];
    const returned = bodyValue(declaration);
    check(params.length === expected && params.every(Boolean) && key(property(returned, "path")) === params[0],
      declaration, "Unrecognized route factory signature");
    const spec = { name };
    const expectedKeys = { screen: ["path", "lazy"], page: ["path", "Component", "errorElement"],
      redirect: ["path", "element"] }[name];
    check(returned.properties.length === expectedKeys.length &&
      returned.properties.every(p => expectedKeys.includes(key(p.name))), declaration, "Unhandled route factory field");
    const tags = find(declaration, isTag);
    if (name === "redirect") {
      const nav = property(returned, "element");
      check(isTag(nav) && tag(nav) === "Navigate" && key(attr(nav, "to")) === params[1], nav, "Ambiguous redirect factory");
    } else if (name === "screen") {
      const guard = only(tags.filter(n => tag(n) === "RouteGuard"), call, "Expected screen permission guard");
      component(guard.tagName);
      const lazy = property(returned, "lazy");
      check(declaration.parameters[3].dotDotDotToken && attr(guard, "perms") && ts.isIdentifier(attr(guard, "perms"))
        && key(attr(guard, "perms")) === params[3]
        && ts.isArrowFunction(lazy) && find(lazy, n => ts.isCallExpression(n) && key(n.expression) === params[2]).length === 1,
      call, "Unverified screen loader or permission binding");
      const actual = fn(property(bodyValue(lazy), "Component"));
      const rendered = actual && bodyValue(actual);
      check(rendered && ts.isJsxElement(rendered) && rendered.openingElement === guard, call, "Unused screen guard");
    } else {
      const guard = property(returned, "Component");
      const gate = fn(guard);
      check(gate && find(gate, n => isTag(n) && tag(n) === "Denied").length === 2,
        guard, "The returned page component must own both access checks");
      const access = only(find(declaration, n => ts.isElementAccessExpression(n) &&
        ts.isCallExpression(n.parent)), declaration, "Expected one generated page importer");
      const loaders = constant(access.expression);
      check(loaders && ts.isCallExpression(loaders) && ts.isPropertyAccessExpression(loaders.expression)
        && loaders.expression.name.text === "glob" && ts.isMetaProperty(loaders.expression.expression)
        && loaders.arguments.length === 1 && text(loaders.arguments[0], call, "Dynamic glob") === "./pages/**/*.tsx",
      call, "Unsupported generated page imports");
      const file = access.argumentExpression;
      check(ts.isBinaryExpression(file) && file.operatorToken.kind === ts.SyntaxKind.PlusToken
        && ts.isBinaryExpression(file.left) && file.left.operatorToken.kind === ts.SyntaxKind.PlusToken
        && text(file.left.left, file, "Dynamic prefix") === "./pages/" && key(file.left.right) === params[1]
        && text(file.right, file, "Dynamic suffix") === ".tsx", file, "Generated page path requires review");
      only(find(declaration, n => ts.isElementAccessExpression(n) && key(n.argumentExpression) === params[2]),
        declaration, "Unverified page export binding");
      const blocks = find(declaration, n => ts.isIfStatement(n) &&
        find(n.thenStatement, t => isTag(t) && tag(t) === "Denied").length > 0);
      const nav = only(blocks.filter(b => find(b.expression, n => ts.isCallExpression(n)
        && imported(n.expression)?.name === "navigation").length > 0), declaration, "Unknown navigation gate");
      const compare = n => ts.isBinaryExpression(n) && n.operatorToken.kind === ts.SyntaxKind.EqualsEqualsEqualsToken;
      const rejectWhenAbsent = expression => ts.isBinaryExpression(expression) &&
        expression.operatorToken.kind === ts.SyntaxKind.AmpersandAmpersandToken &&
        ts.isPrefixUnaryExpression(expression.right) && expression.right.operator === ts.SyntaxKind.ExclamationToken;
      check(rejectWhenAbsent(nav.expression) && key(nav.expression.left) === params[4], nav, "Unrecognized navigation policy");
      const match = unwrap(nav.expression.right.operand);
      check(ts.isCallExpression(match) && ts.isPropertyAccessExpression(match.expression) &&
        match.expression.name.text === "some" && match.arguments.length === 1 &&
        ts.isArrowFunction(match.arguments[0]) && compare(bodyValue(match.arguments[0])),
      nav, "Unknown navigation membership test");
      only(find(nav.expression, n => compare(n) && key(n.right) === params[4]
        && ts.isPropertyAccessExpression(n.left) && n.left.name.text === "to"), nav, "Unverified navigation selector");
      const pageGate = only(blocks.filter(b => b !== nav), declaration, "Ambiguous page guard");
      check(rejectWhenAbsent(pageGate.expression), pageGate, "Unrecognized page policy");
      const test = only(find(pageGate.expression, n => compare(n) && key(n.left) === params[1]), pageGate, "Dynamic file guard");
      spec.file = text(test.right, test, "Unknown guarded page");
      function requirements(node) {
        node = unwrap(node);
        if (ts.isBinaryExpression(node) && node.operatorToken.kind === ts.SyntaxKind.AmpersandAmpersandToken)
          return [...requirements(node.left), ...requirements(node.right)];
        check(ts.isCallExpression(node) && key(node.expression) === "can" && node.arguments.length === 1,
          node, "Unexpected permission mode");
        return [text(node.arguments[0], node, "Dynamic page guard")];
      }
      spec.permissions = requirements(pageGate.expression.right.operand).sort();
    }
    routeFactories.set(declaration, spec);
    return spec;
  }

  function factory(call) {
    const spec = verifyFactory(call);
    const [path, first, second, fourth, fifth] = call.arguments;
    const entry = { path: text(path, call, "Dynamic route path"), guards: [], protectedRoute: false };
    if (spec.name === "redirect") {
      check(call.arguments.length === 2, call, "Unexpected redirect options");
      entry.redirect = text(first, call, "Dynamic redirect");
    } else if (spec.name === "screen") {
      check(call.arguments.length >= 3, call, "Incomplete screen");
      entry.target = lazyTarget(second, null, labels(first, call));
      const perms = call.arguments.slice(3).map(perm).sort();
      if (perms.length) entry.guards.push(perms);
    } else {
      check(call.arguments.length >= 3 && call.arguments.length <= 5, call, "Unsupported page options");
      const file = text(first, call, "Dynamic import name");
      check(/^[\w-]+(?:\/[\w-]+)*$/.test(file), call, "Unsafe or unresolvable page file");
      entry.target = { ...exported(call, internal(call, "./pages/" + file + ".tsx"),
        text(second, call, "Dynamic export")), namespaces: labels(fourth, call) };
      if (fifth) {
        entry.navigation = text(fifth, call, "Dynamic navigation guard");
        check(entry.navigation.startsWith("/"), call, "Unsupported navigation reference");
        entry.guards.push(["navigation:" + entry.navigation]);
      }
      if (spec.file === file) entry.guards.push(spec.permissions);
    }
    return entry;
  }
  function route(node) {
    node = unwrap(node);
    if (ts.isCallExpression(node)) return factory(node);
    check(ts.isObjectLiteralExpression(node), node, "Unsupported route declaration");
    let value = { guards: [], protectedRoute: false };
    const fields = new Map();
    for (const part of node.properties) {
      if (ts.isSpreadAssignment(part)) {
        check(!fields.size && value.path === undefined && ts.isCallExpression(part.expression), part, "Ambiguous route spread");
        value = factory(part.expression);
        continue;
      }
      const name = key(part.name);
      check(ts.isPropertyAssignment(part) && !fields.has(name) &&
        ["path", "index", "element", "Component", "children", "errorElement", "hydrateFallbackElement"].includes(name),
      part, "Duplicate, dynamic or unsupported route field");
      fields.set(name, unwrap(part.initializer));
    }
    if (value.path !== undefined)
      check([...fields.keys()].every(n => n === "children"), node, "A spread route cannot be overridden");
    if (fields.has("path")) value.path = text(fields.get("path"), node, "Dynamic route path");
    if (fields.has("index")) {
      check(fields.get("index").kind === ts.SyntaxKind.TrueKeyword && !fields.has("path")
        && !fields.has("children"), node, "Ambiguous index route");
      value.index = true;
    }
    check(!fields.has("element") || !fields.has("Component"), node, "Multiple route components");
    if (fields.has("element")) element(fields.get("element"), value);
    if (fields.has("Component")) {
      const name = fields.get("Component");
      const target = component(name);
      if (target.member === "ProtectedRoute") value.protectedRoute = true;
      else value.target = target;
    }
    value.children = fields.get("children");
    check(value.path !== undefined || value.index || value.children, node, "Route has no path, index or children");
    check(value.target || value.redirect || value.children, node, "Route destination missing");
    check(!value.redirect || !value.children, node, "Redirect with children");
    return value;
  }
  function add(screen, source, node) {
    const patterns = [""];
    for (const part of screen.path.split("/").filter(Boolean)) {
      const optional = part.endsWith("?");
      const piece = optional ? part.slice(0, -1) : part;
      check(piece && !piece.includes("?") && (!optional || /^:\w+$/.test(piece)) && patterns.length < 32,
        node, "Unrecognized or excessive optional path segments");
      const withPart = patterns.map(prefix => prefix + "/" + piece);
      if (!optional) patterns.length = 0;
      patterns.push(...withPart);
    }
    for (const pattern of patterns) {
      const path = pattern || "/";
      const id = [screen.app, path.toLowerCase().replace(/:[^/]+/g, ":"), Boolean(screen.index)].join("|");
      check(!identities.has(id), node, "Ambiguous route " + screen.path);
      identities.add(id);
      navigationPaths.push({ app: screen.app, path });
    }
    screens.push(screen);
    screenSources.push({ app: screen.app, path: screen.path, index: Boolean(screen.index), ...source });
  }
  function table(node, app, parent = { path: "", guards: [], protectedRoute: false, layouts: [] }, ancestors = new Set()) {
    const expr = unwrap(node);
    check(expr && !ancestors.has(expr), node, "Cyclic router definition");
    const next = new Set(ancestors).add(expr);
    if (ts.isIdentifier(expr)) {
      const literal = constant(expr);
      check(literal, expr, "Missing or mutable route array");
      return table(literal, app, parent, next);
    }
    const entries = array(expr, expr);
    check(entries.length, expr, "Empty route array");
    for (const child of entries) {
      if (ts.isSpreadElement(child)) { table(child.expression, app, parent, next); continue; }
      const item = route(child);
      const raw = item.path?.startsWith("/") ? item.path :
        [parent.path, item.path].filter(Boolean).join("/");
      const path = "/" + raw.replace(/^\/+/, "");
      const guards = [...parent.guards, ...item.guards];
      const protectedRoute = parent.protectedRoute || item.protectedRoute;
      if (item.path !== undefined || item.index) add({
        app, path, index: Boolean(item.index), protectedRoute,
        components: item.target ? [item.target.member] : [], redirect: item.redirect ?? null, guards
      }, { source: item.target ?? null, layouts: parent.layouts, navigation: item.navigation ?? null }, child);
      if (item.children) table(item.children, app, {path, guards, protectedRoute,
        layouts: item.target ? [...parent.layouts, item.target] : parent.layouts }, next);
    }
  }

  function mobile(tree) {
    const rendered = find(tree, isTag).map(tag => tag.tagName);
    const candidates = [];
    for (const node of rendered) {
      const ref = constant(node);
      if (!ref || !ts.isElementAccessExpression(ref)) continue;
      const table = constant(ref.expression);
      if (table && ts.isObjectLiteralExpression(table)) candidates.push({table, ref});
    }
    const { table: views, ref } = only(candidates, tree, "Review mobile section dispatcher");
    check(views.properties.length, views, "No mobile sections");
    const requireMap = find(tree, part => ts.isElementAccessExpression(part)
      && imported(part.expression)?.name === "requirements");
    const permissions = new Map();
    if (requireMap.length) {
      const selector = only(requireMap, tree, "Ambiguous mobile permissions");
      check(ts.isIdentifier(ref.argumentExpression) && ts.isIdentifier(selector.argumentExpression)
        && declarationId(ref.argumentExpression) === declarationId(selector.argumentExpression),
      selector, "Permissions use a different section selector");
      const mod = imported(selector.expression);
      const target = internal(selector, mod.specifier);
      const source = files.get(target);
      exported(selector, target, "requirements");
      const entry = only(find(source, n => ts.isVariableDeclaration(n) && key(n.name) === "requirements"),
        source, "Missing mobile permission dictionary");
      const requirements = unwrap(entry.initializer);
      check(requirements && ts.isObjectLiteralExpression(requirements), source, "Dynamic mobile permission dictionary");
      for (const prop of requirements.properties) {
        const label = key(prop.name);
        check(ts.isPropertyAssignment(prop) && label && !permissions.has(label), prop, "Ambiguous mobile permission");
        const right = text(prop.initializer, prop, "Non-literal mobile permission");
        permissions.set(label, right);
        if (right) mobilePermissions.add(right);
      }
      check(permissions.size === views.properties.length && find(tree, n => ts.isCallExpression(n)
        && key(n.expression) === "can" && constant(n.arguments[0]) === selector).length === 1,
      tree, "Incomplete mobile permissions or unused guard");
    } else {
      check(find(tree, n => ts.isCallExpression(n) && ts.isPropertyAccessExpression(n.expression)
        && n.expression.name.text === "can" && n.arguments[0] && ts.isStringLiteralLike(n.arguments[0])).length,
      tree, "Unrecognized mobile permission policy");
    }
    for (const row of views.properties) {
      const name = key(row.name);
      check(name && ts.isPropertyAssignment(row) && ts.isIdentifier(row.initializer)
        && (!permissions.size || permissions.has(name)), row, "Missing or dynamic mobile section mapping");
      const target = component(row.initializer);
      add({ app: "mobile", path: "/section/" + name, components: [target.member] },
        { source: target, declaredPermission: permissions.get(name) ?? null }, row);
    }
    function declarationId(node) {
      const decl = ctx.declaration(node);
      check(decl, node, "Unknown mobile section selector");
      return decl;
    }
  }
  for (const [file, tree] of files) {
    const app = file.split("/")[1];
    visit(tree, node => {
      if (!ts.isCallExpression(node)) return;
      const callee = node.expression;
      if (app === "mobile") {
        const id = ts.isPropertyAccessExpression(callee) ? callee.name.text : key(callee);
        const value = node.arguments[0];
        if (id === "can" && value && ts.isStringLiteralLike(value)) mobilePermissions.add(value.text);
      } else if (imported(callee)?.name === "createBrowserRouter" || key(callee) === "createBrowserRouter") {
        check(imported(callee)?.specifier === "react-router-dom" && node.arguments.length === 1
          && !routers.has(app), node, "Ambiguous or unsupported router");
        routers.set(app, node);
        table(node.arguments[0], app);
      }
    });
  }
  const section = files.get("clients/mobile/app/section/[name].tsx");
  if (!section) throw new Error("Missing mobile section entry");
  mobile(section);
  for (const app of ["admin", "dashboard"]) if (!routers.has(app)) throw new Error("Missing " + app + " router");
  return { screens, screenSources, navigationPaths, mobilePermissions: [...mobilePermissions].sort() };
}

module.exports = { readRoutes };
