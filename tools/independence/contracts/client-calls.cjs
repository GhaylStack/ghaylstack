"use strict";

// Static client call inventory. No values from headers, bodies, URL queries,
// configuration or template parameters go into the public capture.
function readCalls(ctx) {
  const { ts, files, visit, unwrap, constant, fn, imported, key, find } = ctx;
  const calls = [], unresolvedCalls = [], excludedCalls = [];
  const imports = [], operations = new Map();
  // Keep caller references separate from the transport count. A named import
  // can directly invoke a helper in another module. Require a single exported
  // function with one recognizable transport before associating a route.
  function observe(node, item) {
    let fn = node.parent;
    while (fn && !ts.isFunctionLike(fn)) fn = fn.parent;
    if (!fn || !ts.isFunctionDeclaration(fn) || !fn.name || !ts.isSourceFile(fn.parent) ||
        !fn.modifiers?.some(m => m.kind === ts.SyntaxKind.ExportKeyword) ||
        fn.modifiers.some(m => m.kind === ts.SyntaxKind.DefaultKeyword) ||
        ctx.declaration(fn.name) !== fn) return;
    const id = item.file + "#" + fn.name.text;
    const ambiguous = operations.has(id) || item.path === "unresolved" ||
      item.method === "dynamic" || item.via;
    operations.set(id, ambiguous ? null : item);
  }
  function delegatedCalls() {
    const links = [];
    for (const {file, node, info} of imports) {
      const matches = ctx.candidates(node, info.specifier);
      if (matches.length !== 1 || matches[0] === file) continue;
      const transport = operations.get(matches[0] + "#" + info.name);
      if (!transport) continue;
      links.push({ app: transport.app, file, helper: node.expression.text,
        target: matches[0], member: info.name, method: transport.method, path: transport.path });
    }
    return links;
  }
  const methods = /^(GET|POST|PUT|PATCH|DELETE|OPTIONS|HEAD)$/;
  const segment = "\u0001", unknown = "\u0002", origin = "\u0003";
  const leaf = expr => ts.isPropertyAccessExpression(expr) ? key(expr.name) : key(expr);
  function alias(node) {
    const info = imported(node);
    if (!info) return;
    const source = info.specifier;
    if (/(?:^|\/)lib\/api-client$/.test(source) && ["apiFetch", "apiBlob"].includes(info.name))
      return info.name;
    if ((source === "./http" || /\/api\/http$/.test(source)) && ["get","send","params","id"].includes(info.name))
      return info.name;
    if ((source === "./transport" || /\/api\/transport$/.test(source)) && ["post","search","segment"].includes(info.name))
      return info.name;
    if (/(?:^|\/)native$/.test(source) && info.name === "call") return "call";
    if (/(?:^|\/)ui$/.test(source) && info.name === "useData") return "useData";
  }
  function verb(node) {
    if (!node) return "dynamic";
    const value = unwrap(node);
    if (ts.isStringLiteralLike(value) && methods.test(value.text.toUpperCase())) return value.text.toUpperCase();
    return "dynamic";
  }
  function options(input, seen = new Set()) {
    if (!input) return "GET";
    const node = unwrap(input);
    if (seen.has(node) || seen.size > 15) return "dynamic";
    const further = new Set(seen).add(node);
    const init = constant(node);
    if (init) return options(init, further);
    if (ts.isCallExpression(node)) {
      const helper = fn(node.expression);
      if (helper && ts.isBlock(helper.body) && helper.body.statements.length === 1 &&
          ts.isReturnStatement(helper.body.statements[0]) && helper.body.statements[0].expression)
        return options(helper.body.statements[0].expression, further);
      return "dynamic";
    }
    if (!ts.isObjectLiteralExpression(node)) return "dynamic";
    let result = "GET";
    for (const part of node.properties) {
      if (ts.isSpreadAssignment(part) || !key(part.name)) result = "dynamic";
      else if (key(part.name) === "method") result = ts.isPropertyAssignment(part) ? verb(part.initializer) : "dynamic";
    }
    return result;
  }
  function pathExpression(raw, bindings = new Map(), ancestors = new Set(), optional = false) {
    const node = unwrap(raw);
    if (!node || ancestors.has(node) || ancestors.size > 30) return unknown;
    const active = new Set(ancestors).add(node);
    const read = part => pathExpression(part, bindings, active, optional);
    // A query delimiter ends path analysis even when values use templates.
    const literal = value => {
      if (/[\u0000-\u001f]/.test(value)) return unknown;
      const cut = value.search(/[?#]/);
      return cut === -1 ? value : value.slice(0, cut) + "?";
    };
    if (ts.isStringLiteralLike(node)) return literal(node.text);
    if (ts.isTemplateExpression(node)) {
      let out = literal(node.head.text);
      for (const span of node.templateSpans) {
        if (out.includes("?")) break;
        out += read(span.expression) + literal(span.literal.text);
      }
      return out;
    }
    if (ts.isBinaryExpression(node) && node.operatorToken.kind === ts.SyntaxKind.PlusToken) {
      const left = read(node.left);
      return left.includes("?") ? left : left + read(node.right);
    }
    if (ts.isConditionalExpression(node)) {
      const choices = [read(node.whenTrue), read(node.whenFalse)];
      const base = choices.map(path => path.split("?", 1)[0]);
      if (optional && choices.includes("")) return choices.find(value => value !== "") ?? "";
      return base[0] === base[1] ? base[0] : unknown;
    }
    if (ts.isIdentifier(node)) {
      const decl = ctx.declaration(node);
      if (bindings.has(decl)) return bindings.get(decl);
      const value = constant(node);
      if (value) return read(value);
    }
    if (ts.isPropertyAccessExpression(node) && node.name.text === "apiBase"
        && key(node.expression) === "env") return origin;
    if (ts.isCallExpression(node)) {
      const callee = node.expression;
      const named = alias(callee);
      if (named === "search") return read(node.arguments[0]);
      if (named === "params") return "?";
      if (named === "id" || named === "segment" || key(callee) === "encodeURIComponent") return segment;
      const definition = fn(callee);
      // Only simple local URL factories. A helper accepting an arbitrary
      // resource path, conditional destination or computed action is unknown.
      if (definition && definition.body && ts.isArrowFunction(definition) &&
          !ts.isBlock(definition.body) && definition.parameters.length === node.arguments.length &&
          !definition.parameters.some(p => !ts.isIdentifier(p.name) || p.dotDotDotToken)) {
        const mapped = new Map(bindings);
        definition.parameters.forEach((p, i) => mapped.set(p, read(node.arguments[i])));
        return pathExpression(definition.body, mapped, active, optional);
      }
    }
    // An unencoded identifier is only useful as a candidate route segment.
    // Never collapse a whole path, action, or arbitrary suffix into an ID.
    const valueName = leaf(node);
    if ((ts.isIdentifier(node) || ts.isPropertyAccessExpression(node))
        && valueName && /^(?:id|[A-Za-z]+Id|emoji|slug|format)$/.test(valueName)) return segment;
    return unknown;
  }

  function pathOf(input, mode, bindings) {
    let path = pathExpression(input, bindings, new Set(), mode === "optional").split("?", 1)[0];
    if (!path || path.includes(unknown)) return "unresolved";
    if (path.startsWith(origin + "/")) path = path.slice(1);
    if (mode === "organizations" || mode === "workflows") {
      if (!/^\/?[a-z][a-z\d-]*(?:\/|$)/.test(path)) return "unresolved";
      path = "/api/v1/" + mode + "/" + path.replace(/^\//, "");
    } else if (mode === "relative" || mode === "optional") {
      if (!/^\/?[a-z][a-z\d-]*(?:\/|$)/.test(path)) return "unresolved";
      path = "/api/v1/" + path.replace(/^\//, "");
    } else if (mode === "versioned" && !path.startsWith("/api/v1/")) {
      if (!/^\/[a-z][a-z\d-]*(?:\/|$)/.test(path)) return "unresolved";
      path = "/api/v1" + path;
    }
    if (!/^\/(?:api\/v[1-9]\d*|health)\/.+/.test(path)) return "unresolved";
    const pieces = path.split("/");
    if (pieces.some((item, i) => i && (item === "" ? i !== pieces.length - 1 :
        item !== segment && !/^(?:[a-z][\w.-]{0,60}|2fa)$/i.test(item)))) return "unresolved";
    return path.split(segment).join("{}");
  }

  // Recognize the two imported dashboard resource hooks only after following
  // their declared transport and checking its fixed resource prefix.
  function resourceCall(node) {
    const callee = node.expression;
    const mutation = ts.isPropertyAccessExpression(callee) && ["mutate","mutateAsync"].includes(callee.name.text);
    const reference = mutation ? constant(callee.expression) : node;
    if (!reference || !ts.isCallExpression(reference)) return;
    const hook = imported(reference.expression);
    const family = { useOrganizations: "organizations", useOrganizationWrite: "organizations",
      useWorkflow: "workflows", useWorkflowWrite: "workflows" }[hook?.name];
    if (!family || hook.specifier !== "./hooks" || mutation !== hook.name.endsWith("Write")) return;
    const unresolved = { method: "dynamic", input: undefined, mode: family };
    const hooksFile = ctx.internal(reference, hook.specifier);
    const hooks = find(files.get(hooksFile), n => ts.isFunctionDeclaration(n) && key(n.name) === hook.name);
    if (hooks.length !== 1) return unresolved;
    const apiName = (mutation ? "write" : "read") + (family === "organizations" ? "Organization" : "Workflow");
    const wrappers = find(hooks[0], n => ts.isIdentifier(n) && imported(n)?.name === apiName);
    if (wrappers.length !== 1) return unresolved;
    const target = wrappers[0];
    if (mutation) {
      if (!ts.isPropertyAssignment(target.parent) || key(target.parent.name) !== "mutationFn") return unresolved;
    } else if (!ts.isCallExpression(target.parent) ||
        ctx.declaration(target.parent.arguments[0]) !== hooks[0].parameters[0]) return unresolved;
    const apiFile = ctx.internal(target, imported(target).specifier);
    const declarations = find(files.get(apiFile), n => ts.isVariableDeclaration(n) && key(n.name) === apiName);
    if (declarations.length !== 1) return unresolved;
    const wrapper = declarations[0].initializer;
    if (!wrapper || !ts.isArrowFunction(wrapper) || !ts.isCallExpression(wrapper.body)) return unresolved;
    const transport = wrapper.body;
    const helper = alias(transport.expression);
    if (helper !== "apiFetch" && helper !== (mutation ? "send" : "get")) return unresolved;
    const path = transport.arguments[helper === "send" ? 1 : 0];
    const parameter = wrapper.parameters[0].name;
    const owner = ts.isObjectBindingPattern(parameter)
      ? parameter.elements.find(p => key(p.name) === "path") : wrapper.parameters[0];
    if (!owner) return unresolved;
    if (ts.isTemplateExpression(path)) {
      if (path.head.text !== "/api/v1/" + family + "/" || path.templateSpans.length !== 1
          || path.templateSpans[0].literal.text || ctx.declaration(path.templateSpans[0].expression) !== owner)
        return unresolved;
    } else if (ts.isCallExpression(path)) {
      const factory = fn(path.expression);
      if (!factory || ctx.declaration(path.arguments[0]) !== owner || !ts.isBinaryExpression(factory.body)
          || factory.body.operatorToken.kind !== ts.SyntaxKind.PlusToken
          || !ts.isStringLiteralLike(factory.body.left) || factory.body.left.text !== "/" + family + "/")
        return unresolved;
      const suffix = factory.body.right;
      if (!ts.isCallExpression(suffix) || !ts.isPropertyAccessExpression(suffix.expression)
          || suffix.expression.name.text !== "replace" || ctx.declaration(suffix.expression.expression) !== factory.parameters[0]
          || suffix.arguments[0]?.getText() !== "/^\\/+/" || suffix.arguments[1]?.text !== "") return unresolved;
    } else return unresolved;
    const params = node.arguments[0];
    if (!mutation) return {input:params, method:"GET", mode:family};
    if (!params || !ts.isObjectLiteralExpression(params) || params.properties.some(p => !key(p.name)))
      return unresolved;
    const selectors = params.properties.filter(p => key(p.name) === "path");
    const overrides = params.properties.filter(p => key(p.name) === "method");
    if (selectors.length !== 1 || overrides.length > 1 || !ts.isPropertyAssignment(selectors[0])) return unresolved;
    const methodSource = helper === "send" ? transport.arguments[0] : transport.arguments[1];
    let method = helper === "send" ? verb(methodSource) : options(methodSource);
    if (method === "dynamic" && ts.isObjectBindingPattern(parameter)) {
      const option = parameter.elements.find(p => key(p.name) === "method");
      if (!option) return unresolved;
      method = verb(overrides.length ? overrides[0].initializer : option.initializer);
    }
    return { input:selectors[0].initializer, method, mode:family };
  }

  // A local transport wrapper can have distinct, statically visible callers.
  // Keep the dynamic call itself in the unknown inventory and only add
  // references whose complete path and verb follow from a concrete invocation.
  function expandLocal(node, input, mode, source, method) {
    if (!input || method === "dynamic") return;
    const tree = node.getSourceFile();
    for (let parent = node.parent; parent && !ts.isSourceFile(parent); parent = parent.parent) {
      if (!ts.isFunctionDeclaration(parent) && !ts.isArrowFunction(parent)) continue;
      if (!parent.parameters.length) continue;
      const container = parent;
      const callsites = find(tree, n => ts.isCallExpression(n) && fn(n.expression) === container);
      for (const call of callsites) {
        const bindings = new Map();
        container.parameters.forEach((p, i) => {
          if (ts.isIdentifier(p.name)) bindings.set(p, pathExpression(call.arguments[i]));
        });
        const path = pathOf(input, mode, bindings);
        if (path !== "unresolved") calls.push({ ...source, method, path, via: "local argument" });
      }
      if (ts.isFunctionDeclaration(container) && container.parameters.length === 1) {
        const pattern = container.parameters[0].name;
        if (ts.isObjectBindingPattern(pattern) && ts.isIdentifier(input)) {
          const prop = pattern.elements.find(member => member === ctx.declaration(input));
          if (prop) for (const tag of find(tree, n => ts.isJsxSelfClosingElement(n) && fn(n.tagName) === container)) {
            if (tag.attributes.properties.some(ts.isJsxSpreadAttribute)) continue;
            const fields = tag.attributes.properties.filter(a => key(a.name) === key(prop.propertyName || prop.name));
            if (fields.length !== 1 || !fields[0].initializer || !ts.isJsxExpression(fields[0].initializer)) continue;
            const path = pathOf(fields[0].initializer.expression, mode);
            if (path !== "unresolved") calls.push({ ...source, method, path, via: "component property" });
          }
        }
      }
      if (callsites.length) break;
    }
  }

  function inspect(file, node) {
    const app = file.split("/")[1];
    const [first, second] = node.arguments;
    const callee = node.expression;
    const helper = leaf(callee);
    const importedName = alias(callee);
    const source = {app, file, helper};
    const line = node.getSourceFile().getLineAndCharacterOfPosition(node.getStart()).line + 1;
    let input = first, mode = "raw", method = "dynamic";
    if (ts.isIdentifier(callee) && helper === "fetch") {
      method = options(second);
    } else if (ts.isPropertyAccessExpression(callee) && key(callee.expression) === "xhr" && helper === "open") {
      method = verb(first);
      input = second;
    } else if (app !== "mobile") {
      const hook = app === "dashboard" && resourceCall(node);
      if (hook) {
        ({ mode, method, input } = hook);
        source.via = "resource hook";
      } else if (["apiFetch", "apiBlob", "get"].includes(importedName) ||
          (file.endsWith("/lib/api-client.ts") && ["apiFetch", "attempt"].includes(helper))) {
        mode = "versioned";
        method = options(second);
      } else if (importedName === "post") {
        method = "POST";
        mode = "versioned";
      } else if (importedName === "send") {
        method = verb(first);
        input = second;
        mode = "versioned";
      } else if (ts.isIdentifier(callee) && ["apiFetch", "apiBlob"].includes(helper)) {
        input = undefined;
      } else return;
    } else if (ts.isIdentifier(callee) && (importedName === "call" ||
        (helper === "call" && file.endsWith("/native.ts")))) {
      mode = "relative";
      method = second ? verb(second) : "GET";
    } else if (importedName === "useData") {
      mode = "optional";
      method = "GET";
    } else if (helper === "write" && ts.isIdentifier(callee)) {
      const init = constant(callee);
      if (init && ts.isCallExpression(init) && ["useWrites", "useTicketWrites"].includes(key(init.expression))) {
        mode = "relative";
        if (verb(first) !== "dynamic") { method = verb(first); input = second; }
        else method = verb(second);
      } else input = undefined;
    } else if (ts.isPropertyAccessExpression(callee) && ["send", "request"].includes(helper)) {
      method = options(second);
    } else if (["write","send","call","request","useData"].includes(helper)) {
      if (helper === "write" && ts.isPropertyAccessExpression(callee) &&
          ts.isPropertyAccessExpression(callee.expression) && callee.expression.name.text === "vault") {
        excludedCalls.push({ ...source, line, reason: "local storage" });
        return;
      }
      input = undefined;
    } else return;

    const path = pathOf(input, mode);
    const item = {...source, method, path};
    observe(node, item);
    if (path === "unresolved" || method === "dynamic") {
      unresolvedCalls.push({...item,line});
      expandLocal(node, input, mode, source, method);
    }
    else calls.push(item);
  }
  for (const [file, tree] of files) visit(tree, node => {
    if (!ts.isCallExpression(node)) return;
    const info = imported(node.expression);
    if (info && info.name !== "default" && (info.specifier.startsWith(".") || info.specifier.startsWith("@/")))
      imports.push({file, node, info});
    inspect(file, node);
  });
  return { calls, unresolvedCalls, excludedCalls, delegatedCalls: delegatedCalls() };
}
module.exports = { readCalls };
