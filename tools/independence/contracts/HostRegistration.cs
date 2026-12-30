using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ghayl.ContractProbe;

// This inventory reads syntax only. The runtime probe independently enumerates loaded modules.
internal static class HostRegistration
{
    private static InvalidDataException Unsupported() =>
        new("Host registration needs source review.");

    internal static string[] Inspect(string source)
    {
        var unit = CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot();
        if (unit.ContainsDiagnostics || unit.DescendantTrivia().Any(t =>
                t.GetStructure() is ConditionalDirectiveTriviaSyntax || t.IsKind(SyntaxKind.DisabledTextTrivia)))
        {
            throw Unsupported();
        }

        var calls = unit.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(call => call.Expression switch
            {
                MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText == "AddModules",
                MemberBindingExpressionSyntax binding => binding.Name.Identifier.ValueText == "AddModules",
                SimpleNameSyntax name => name.Identifier.ValueText == "AddModules",
                _ => false
            }).ToArray();

        if (calls.Length != 1 || calls[0] is not
            {
                Expression: MemberAccessExpressionSyntax
                {
                    Expression: IdentifierNameSyntax { Identifier.ValueText: "builder" },
                    Name: IdentifierNameSyntax
                },
                Parent: ExpressionStatementSyntax
                {
                    Parent: GlobalStatementSyntax or BlockSyntax { Parent: MethodDeclarationSyntax }
                }
            } registration)
        {
            throw Unsupported();
        }

        var args = registration.ArgumentList.Arguments;
        if (args.Count == 0 || args.Any(a => a.NameColon != null || a.RefKindKeyword != default))
        {
            throw Unsupported();
        }

        var members = args.Count == 1 && args[0].Expression is IdentifierNameSyntax list
            ? ResolveList(registration, list)
            : args.Select(arg => arg.Expression);
        var names = members.Select(ModuleName).Order(StringComparer.Ordinal).ToArray();
        if (names.Length == 0 || names.Distinct(StringComparer.Ordinal).Count() != names.Length)
        {
            throw Unsupported();
        }
        return names;
    }

    private static IEnumerable<ExpressionSyntax> ResolveList(
        InvocationExpressionSyntax registration, IdentifierNameSyntax alias)
    {
        // Both reviewed hosts declare their arrays in the same block as the registration.
        var container = registration.Parent!.Parent!;
        var scope = container is GlobalStatementSyntax ? container.Parent! : container;
        var key = alias.Identifier.ValueText;
        var declaration = scope.DescendantNodes().OfType<VariableDeclaratorSyntax>()
            .Where(v => v.Identifier.ValueText == key).SingleOrDefault();
        if (declaration?.Parent is not VariableDeclarationSyntax { Parent: LocalDeclarationStatementSyntax local }
            || local.SpanStart >= registration.SpanStart
            || (local.Parent != container && local.Parent?.Parent != scope))
        {
            throw Unsupported();
        }

        foreach (var reference in scope.DescendantNodes().OfType<IdentifierNameSyntax>())
        {
            if (reference.Identifier.ValueText != key || reference == alias)
            {
                continue;
            }
            // The migrator also passes this list to its mediator registration.
            if (reference.Parent is not ArgumentSyntax argument
                || argument.NameColon != null || argument.RefKindKeyword != default
                || argument.Parent?.Parent is not InvocationExpressionSyntax
                {
                    Expression: MemberAccessExpressionSyntax
                    {
                        Expression: IdentifierNameSyntax { Identifier.ValueText: "services" },
                        Name: IdentifierNameSyntax { Identifier.ValueText: "EnableMediator" }
                    },
                    ArgumentList.Arguments.Count: 1
                })
            {
                throw Unsupported();
            }
        }

        return declaration.Initializer?.Value switch
        {
            ArrayCreationExpressionSyntax { Initializer: { } values } => values.Expressions,
            CollectionExpressionSyntax values => values.Elements.Select(element =>
                element is ExpressionElementSyntax item ? item.Expression : throw Unsupported()),
            _ => throw Unsupported()
        };
    }

    private static string ModuleName(ExpressionSyntax expression)
    {
        if (expression is not MemberAccessExpressionSyntax
            {
                Expression: TypeOfExpressionSyntax { Type: NameSyntax type },
                Name: IdentifierNameSyntax { Identifier.ValueText: "Assembly" }
            })
        {
            throw Unsupported();
        }
        var name = type switch
        {
            IdentifierNameSyntax single => single.Identifier.ValueText,
            QualifiedNameSyntax { Right: IdentifierNameSyntax part } => part.Identifier.ValueText,
            _ => throw Unsupported()
        };
        return name.Length > "Module".Length && name.EndsWith("Module", StringComparison.Ordinal)
            ? name : throw Unsupported();
    }
}
