using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Inlay.Cli;

internal sealed record Finding(string Code, string Check, string File, int Line, string Message);

internal static class Audit
{
    public static Finding[] Read(IMethodSymbol method, SemanticModel model, string file)
    {
        var node = method.DeclaringSyntaxReferences.Single(r => r.SyntaxTree == model.SyntaxTree).GetSyntax();
        var check = $"{method.ContainingType}.{method.Name}";
        if (node is MethodDeclarationSyntax { Body.Statements.Count: 0 })
            return [new("INLAY303", check, file, node.GetLocation().GetLineSpan().StartLinePosition.Line + 1,
                "The test body is empty.")];
        var findings = new List<Finding>();
        foreach (var call in node.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (model.GetOperation(call) is not IInvocationOperation operation) continue;
            var target = operation.TargetMethod;
            if (target.ContainingType.ToDisplayString() is not ("Xunit.Assert" or "NUnit.Framework.Assert" or
                "NUnit.Framework.Legacy.ClassicAssert")) continue;
            var args = operation.Arguments.Where(a => !a.IsImplicit).OrderBy(a => a.Parameter?.Ordinal).ToArray();
            if (target.Name is "Equal" or "Same" or "AreEqual" or "AreSame" && args.Length >= 2)
            {
                var left = args[0].Value.Syntax;
                var right = args[1].Value.Syntax;
                if (SyntaxFactory.AreEquivalent(left, right))
                    Add("INLAY301", "Both sides of the assertion use the same expression.");
                else if (Initializer(left) is InvocationExpressionSyntax expected &&
                         SyntaxFactory.AreEquivalent(expected, Initializer(right)))
                    Add("INLAY302", "Expected and actual repeat the same call. Check for an independent expectation.");
            }
            if (args.Length > 0 && (target.Name, args[0].Value.ConstantValue) is
                ("True" or "IsTrue", { HasValue: true, Value: true }) or
                ("False" or "IsFalse", { HasValue: true, Value: false }))
                Add("INLAY304", "The assertion condition is a passing compile-time constant.");

            void Add(string code, string message) => findings.Add(new(code, check,
                file, call.GetLocation().GetLineSpan().StartLinePosition.Line + 1, message));
        }
        return [.. findings];

        SyntaxNode Initializer(SyntaxNode expression)
        {
            if (expression is IdentifierNameSyntax id && model.GetSymbolInfo(id).Symbol is ILocalSymbol local &&
                local.DeclaringSyntaxReferences is [var reference] &&
                reference.GetSyntax() is VariableDeclaratorSyntax { Initializer.Value: { } value } &&
                !node.DescendantNodes().OfType<IdentifierNameSyntax>().Any(n => n != id &&
                    n.SpanStart > value.Span.End && n.SpanStart < id.SpanStart &&
                    SymbolEqualityComparer.Default.Equals(model.GetSymbolInfo(n).Symbol, local))) return value;
            return expression;
        }
    }
}
