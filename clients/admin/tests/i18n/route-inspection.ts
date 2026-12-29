import ts from "typescript";

const tree = (file: string, text: string) =>
  ts.createSourceFile(file, text, ts.ScriptTarget.Latest, true, ts.ScriptKind.TSX);

function literal(n?: ts.Node): string {
  if (n && ts.isStringLiteralLike(n)) return n.text;
  throw new Error("Expected an explicit route or namespace");
}

function arrayNames(n?: ts.Expression): string[] {
  if (!n) return [];
  if (ts.isAsExpression(n)) return arrayNames(n.expression);
  if (ts.isArrayLiteralExpression(n)) return n.elements.map(literal);
  throw new Error("The namespace list cannot be verified");
}

export function staticModules(file: string, source: string): string[] {
  const imports: string[] = [];
  for (const stmt of tree(file, source).statements) {
    if (ts.isImportDeclaration(stmt) && !stmt.importClause?.isTypeOnly) {
      imports.push(literal(stmt.moduleSpecifier));
    } else if (ts.isExportDeclaration(stmt) && !stmt.isTypeOnly && stmt.moduleSpecifier) {
      imports.push(literal(stmt.moduleSpecifier));
    }
  }
  return imports;
}

export function catalogNames(source: string, declaration: string): string[] {
  for (const stmt of tree("i18n.ts", source).statements) {
    if (!ts.isVariableStatement(stmt)) continue;
    for (const entry of stmt.declarationList.declarations) {
      if (entry.name.getText() !== declaration || !entry.initializer) continue;
      const value = entry.initializer;
      if (!ts.isObjectLiteralExpression(value)) return arrayNames(value);
      return value.properties.map((prop) => {
        if (!prop.name || !ts.isIdentifier(prop.name)) throw new Error("Unresolved catalog name");
        return prop.name.text;
      });
    }
  }
  throw new Error("Missing catalog declaration " + declaration);
}

export function entries(source: string) {
  const found: { spec: string; labels: string[]; route: string }[] = [];
  const visit = (node: ts.Node) => {
    if (ts.isCallExpression(node) && ts.isIdentifier(node.expression)) {
      const fn = node.expression.text;
      const args = node.arguments;
      if (fn === "screen") {
        const modules: string[] = [];
        const search = (child: ts.Node) => {
          if (ts.isCallExpression(child) && child.expression.kind === ts.SyntaxKind.ImportKeyword) {
            modules.push(literal(child.arguments[0]));
          }
          ts.forEachChild(child, search);
        };
        search(args[2]);
        if (modules.length !== 1) throw new Error("Expected a single dynamic page import");
        found.push({ route: literal(args[0]), spec: modules[0], labels: arrayNames(args[1]) });
      } else if (fn === "page") {
        const file = literal(args[1]);
        if (!literal(args[2])) throw new Error("Missing page export");
        found.push({ route: literal(args[0]), spec: "@/pages/" + file, labels: arrayNames(args[3]) });
      }
    }
    ts.forEachChild(node, visit);
  };
  visit(tree("routes.tsx", source));
  return found;
}
