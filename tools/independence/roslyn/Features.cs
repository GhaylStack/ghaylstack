using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;

namespace SourceAudit;

internal sealed record Body(int FirstLine, int LastLine, int Tokens, string Alpha);
internal sealed record Fingerprint(
    string Commit, string Path, string Blob, string Sha256,
    string Tokens, string Alpha, string Tree, string? Operations,
    int TokenCount, int OperationCount, int BoundApis, int InvalidOperations,
    int ParseErrors, int DisabledRegions, IReadOnlyList<Body> Bodies);
internal sealed record Features(Fingerprint File, ulong[] Lexical, ulong[] Structure, ulong[] Semantics);

internal static class Extract
{
    private static readonly CSharpParseOptions Options = new(LanguageVersion.Latest);
    internal static readonly MetadataReference[] References = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
        .Split(Path.PathSeparator)
        .Where(p => Path.GetFileName(p).StartsWith("System.", StringComparison.Ordinal)
            || Path.GetFileName(p).StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal)
            || Path.GetFileName(p).StartsWith("Microsoft.Extensions.", StringComparison.Ordinal)
            || Path.GetFileName(p) is "netstandard.dll" or "Microsoft.CSharp.dll")
        .Select(p => MetadataReference.CreateFromFile(p)).ToArray();
    internal static readonly SyntaxTree Implicit = CSharpSyntaxTree.ParseText("""
        global using System;
        global using System.Collections.Generic;
        global using System.IO;
        global using System.Linq;
        global using System.Net.Http;
        global using System.Threading;
        global using System.Threading.Tasks;
        """, Options);

    public static IEnumerable<Features> Analyze(GitSnapshot snapshot)
    {
        var files = snapshot.Files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .Select(f => (Input: f, Tree: Parse(f))).ToArray();
        if (files.Length == 0) yield break;

        // A single synthetic compilation supplies BCL and in-tree symbols.
        // It deliberately does not execute the project's build, analyzers or generators.
        var compilation = CSharpCompilation.Create("StaticEvidence",
            files.Select(x => x.Tree).Append(Implicit), References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, concurrentBuild: false));
        foreach (var (input, tree) in files)
        {
            yield return Analyze(snapshot.Commit, input, compilation.GetSemanticModel(tree, ignoreAccessibility: true));
        }
    }

    internal static SyntaxTree Parse(Input input)
    {
        using var bytes = new MemoryStream(input.Bytes);
        return CSharpSyntaxTree.ParseText(SourceText.From(bytes, new UTF8Encoding(false, true),
            throwIfBinaryDetected: true), Options, input.Path);
    }

    internal static Features Analyze(string sha, Input input, SemanticModel model)
    {
        var root = model.SyntaxTree.GetRoot();
        var tokens = root.DescendantTokens().Where(t => !t.IsKind(SyntaxKind.EndOfFileToken)).ToArray();
        string[] text = tokens.Select(t => t.RawKind + ":" + t.Text).ToArray();
        // Preorder (kind, arity) pairs preserve child order and tree boundaries.
        string[] tree = root.DescendantNodesAndTokensAndSelf()
            .Select(x => x.RawKind + ":" + x.ChildNodesAndTokens().Count + ":" + (x.IsMissing ? 1 : 0)).ToArray();

        var bodies = new List<Body>();
        var ops = new List<string>();
        int invalid = 0, bound = 0;
        foreach (var node in root.DescendantNodes())
        {
            SyntaxNode? body = node switch
            {
                BaseMethodDeclarationSyntax m => (SyntaxNode?)m.Body ?? m.ExpressionBody,
                AccessorDeclarationSyntax a => (SyntaxNode?)a.Body ?? a.ExpressionBody,
                LocalFunctionStatementSyntax l => (SyntaxNode?)l.Body ?? l.ExpressionBody,
                AnonymousFunctionExpressionSyntax f => f.Body,
                PropertyDeclarationSyntax p => p.ExpressionBody,
                IndexerDeclarationSyntax i => i.ExpressionBody,
                GlobalStatementSyntax g => g.Statement,
                _ => null
            };
            if (body is null) continue;
            var ts = body.DescendantTokens().ToArray();
            if (ts.Length >= 40)
            {
                var lines = body.GetLocation().GetLineSpan();
                bodies.Add(new Body(lines.StartLinePosition.Line + 1,
                    lines.EndLinePosition.Line + 1, ts.Length, Alpha(ts)));
            }
            // Nested function operations already occur under their enclosing root.
            if (node is LocalFunctionStatementSyntax or AnonymousFunctionExpressionSyntax) continue;
            var operation = model.GetOperation(node) ?? model.GetOperation(body);
            if (operation is null) continue;
            foreach (IOperation op in operation.DescendantsAndSelf())
            {
                if (op.Kind == OperationKind.Invalid) invalid++;
                ISymbol? member = op switch
                {
                    IInvocationOperation call => call.TargetMethod.ReducedFrom ?? call.TargetMethod,
                    IMemberReferenceOperation access => access.Member,
                    IObjectCreationOperation creation => creation.Constructor,
                    _ => null
                };
                string detail = op switch
                {
                    IBinaryOperation binary => binary.OperatorKind.ToString(),
                    IUnaryOperation unary => unary.OperatorKind.ToString(),
                    IBranchOperation branch => branch.BranchKind.ToString(),
                    _ => ""
                };
                if (member != null)
                {
                    bound++;
                    detail = member.ContainingType?.MetadataName + "." + member.MetadataName;
                    if (member is IMethodSymbol method) detail += "/" + method.Parameters.Length;
                }
                ops.Add((int)op.Kind + ":" + (int?)op.Type?.SpecialType + ":" + detail);
            }
        }
        var file = new Fingerprint(sha, input.Path, input.Blob, input.Sha256,
            Digest(text), Alpha(tokens), Digest(tree), ops.Count == 0 ? null : Digest(ops),
            tokens.Length, ops.Count, bound, invalid,
            model.SyntaxTree.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error),
            root.DescendantTrivia().Count(t => t.IsKind(SyntaxKind.DisabledTextTrivia)), bodies);

        return new Features(file, Windows(text, 9), Windows(tree, 17), Windows(ops, 6));
    }

    private static string Alpha(IEnumerable<SyntaxToken> tokens)
    {
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        return Digest(tokens.Select(t =>
        {
            if (!t.IsKind(SyntaxKind.IdentifierToken)) return t.RawKind + ":" + t.Text;
            if (!ids.TryGetValue(t.ValueText, out int n)) ids.Add(t.ValueText, n = ids.Count);
            return t.RawKind + ":" + n;
        }));
    }

    private static string Digest(IEnumerable<string> values)
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true))
        {
            foreach (string value in values) writer.Write(value); // length-prefixed UTF-8
        }
        return Convert.ToHexStringLower(SHA256.HashData(stream.GetBuffer().AsSpan(0, (int)stream.Length)));
    }

    // Non-cryptographic hashes are for approximate search only. Exact comparisons
    // above always use SHA-256 of the full, unambiguous sequence.
    private static ulong[] Windows(IReadOnlyList<string> sequence, int width)
    {
        const ulong prime = 1099511628211;
        const ulong basis = 14695981039346656037;
        if (sequence.Count < width) return [];
        ulong[] entries = new ulong[sequence.Count];
        for (int i = 0; i < entries.Length; i++)
        {
            ulong h = basis;
            foreach (char c in sequence[i]) h = unchecked((h ^ c) * prime);
            entries[i] = h;
        }
        var unique = new HashSet<ulong>();
        for (int start = 0; start <= entries.Length - width; start++)
        {
            ulong h = basis;
            for (int i = start; i < start + width; i++) h = unchecked((h ^ entries[i]) * prime);
            unique.Add(h);
        }
        return [.. unique];
    }
}
