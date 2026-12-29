"use strict";

// Parse tracked files as an in-memory program. The probe never imports the
// client bundle or executes its factories, transforms, or application code.
const { posix } = require("node:path");

function model(ts, sources) {
  const files = new Map();
  const fileName = name => name.replace(/^\//, "");
  const visit = (node, callback) => {
    callback(node);
    ts.forEachChild(node, child => visit(child, callback));
  };
  function find(node, predicate) {
    const hits = [];
    visit(node, part => { if (predicate(part)) hits.push(part); });
    return hits;
  }
  function fail(node, message) {
    const file = node.getSourceFile();
    const { line } = file.getLineAndCharacterOfPosition(node.getStart());
    throw new Error(file.fileName + ":" + (line + 1) + " " + message);
  }
  function requireShape(ok, node, message) {
    if (!ok) fail(node, message);
  }
  function only(entries, node, message) {
    requireShape(entries.length === 1, node, message);
    return entries[0];
  }
  for (const [name, text] of sources) {
    const tree = ts.createSourceFile(name, text, ts.ScriptTarget.Latest, true);
    if (tree.parseDiagnostics.length) throw new Error("Syntax error in " + name);
    files.set(name, tree);
  }
  const program = ts.createProgram([...files.keys()], { noResolve: true, noLib: true,
    types: [], jsx: ts.JsxEmit.Preserve, allowJs: true }, {
    readFile: file => sources.get(fileName(file)),
    getSourceFile: file => files.get(fileName(file)),
    fileExists: file => files.has(fileName(file)),
    getDefaultLibFileName: () => "", getCurrentDirectory: () => "/",
    getCanonicalFileName: name => name, useCaseSensitiveFileNames: () => true,
    getNewLine: () => "\n",
    writeFile: () => { throw new Error("Client analysis is read-only"); }
  });
  const checker = program.getTypeChecker();
  function declaration(node) {
    const entries = checker.getSymbolAtLocation(node)?.declarations ?? [];
    return entries.length === 1 ? entries[0] : undefined;
  }
  function unwrap(node) {
    while (node && (ts.isParenthesizedExpression(node) || ts.isAsExpression(node)
      || ts.isSatisfiesExpression(node) || ts.isNonNullExpression(node))) node = node.expression;
    return node;
  }
  function constant(node) {
    if (!node || !ts.isIdentifier(node)) return;
    const decl = declaration(node);
    if (decl && ts.isVariableDeclaration(decl) && (decl.parent.flags & ts.NodeFlags.Const))
      return unwrap(decl.initializer);
  }
  function fn(node) {
    if (!node || !ts.isIdentifier(node)) return;
    const decl = declaration(node);
    if (decl && ts.isFunctionDeclaration(decl)) return decl;
    const value = constant(node);
    if (value && (ts.isArrowFunction(value) || ts.isFunctionExpression(value))) return value;
  }
  function imported(node) {
    if (!node || !ts.isIdentifier(node)) return;
    const decl = declaration(node);
    if (decl && ts.isImportSpecifier(decl) && !decl.isTypeOnly && !decl.parent.parent.isTypeOnly)
      return { name: (decl.propertyName || decl.name).text, specifier: decl.parent.parent.parent.moduleSpecifier.text };
    if (decl && ts.isImportClause(decl) && !decl.isTypeOnly)
      return { name: "default", specifier: decl.parent.moduleSpecifier.text };
  }
  function candidates(node, specifier) {
    const file = node.getSourceFile().fileName;
    const base = file.split("/").slice(0, 2).join("/") + "/";
    const full = specifier.startsWith("@/") ? posix.join(base, "src", specifier.slice(2))
      : specifier.startsWith(".") ? posix.join(posix.dirname(file), specifier) : null;
    if (!full?.startsWith(base)) return [];
    return ["", ".tsx", ".ts", ".jsx", ".js", "/index.tsx", "/index.ts", "/index.jsx", "/index.js"]
      .map(suffix => full + suffix).filter(candidate => files.has(candidate));
  }
  function internal(node, specifier) {
    return only(candidates(node, specifier), node, "Missing or ambiguous client module");
  }
  function exported(node, target, member) {
    const entry = files.get(target);
    const declarations = entry.statements.filter(statement => {
      if (ts.isExportDeclaration(statement)) return statement.exportClause &&
        ts.isNamedExports(statement.exportClause) && !statement.isTypeOnly &&
        statement.exportClause.elements.some(item => !item.isTypeOnly && item.name.text === member);
      if (ts.isExportAssignment(statement)) return member === "default" && !statement.isExportEquals;
      if (!statement.modifiers?.some(mod => mod.kind === ts.SyntaxKind.ExportKeyword)) return false;
      if (statement.modifiers.some(mod => mod.kind === ts.SyntaxKind.DefaultKeyword)) return member === "default";
      if (ts.isVariableStatement(statement)) return statement.declarationList.declarations.some(d => d.name.text === member);
      return (ts.isFunctionDeclaration(statement) || ts.isClassDeclaration(statement)) && statement.name?.text === member;
    });
    only(declarations, node, "Missing or ambiguous component export " + member);
    return { file: target, member };
  }
  function key(node) {
    if (node && (ts.isStringLiteralLike(node) || ts.isIdentifier(node))) return node.text;
    return undefined;
  }
  function text(node, subject, message) {
    requireShape(node && ts.isStringLiteralLike(unwrap(node)), subject, message);
    return unwrap(node).text;
  }
  return { ts, files, visit, find, fail, only, check: requireShape, declaration,
    unwrap, constant, fn, imported, internal, candidates, exported, key, text };
}

module.exports = { model };
