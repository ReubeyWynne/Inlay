using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace Inlay;

[System.Diagnostics.Conditional("INLAY_KEEP_ASSERTIONS")]
[AttributeUsage(AttributeTargets.All, AllowMultiple = true)]
public sealed class StaticAssertAttribute : Attribute
{
    public StaticAssertAttribute(bool condition) { }
}

[DiagnosticAnalyzer(LanguageNames.CSharp)]
public sealed class Assertions : DiagnosticAnalyzer
{
    static readonly DiagnosticDescriptor Failed = new("INLAY001", "Static assertion failed",
        "Static assertion failed for {0}", "Inlay", DiagnosticSeverity.Error, true);

    public override System.Collections.Immutable.ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics => [Failed, Mutation];
    static readonly DiagnosticDescriptor Mutation = new("INLAY003", "Conditional assertion changes state",
        "Debug.Assert omits this mutation when DEBUG is undefined", "Inlay", DiagnosticSeverity.Error, true);

    static void CheckDebug(SyntaxNodeAnalysisContext context)
    {
        var invocation = (InvocationExpressionSyntax)context.Node;
        if (invocation.Expression.GetLastToken().ValueText != "Assert") return;
        if (context.SemanticModel.GetSymbolInfo(invocation).Symbol?.ContainingType.ToDisplayString() != "System.Diagnostics.Debug") return;
        foreach (var node in invocation.ArgumentList.DescendantNodes(n => n is not AnonymousFunctionExpressionSyntax))
            if (node is AssignmentExpressionSyntax || node.Kind() is SyntaxKind.PreIncrementExpression
                or SyntaxKind.PostIncrementExpression or SyntaxKind.PreDecrementExpression or SyntaxKind.PostDecrementExpression)
                context.ReportDiagnostic(Diagnostic.Create(Mutation, node.GetLocation()));
    }

    public override void Initialize(AnalysisContext context)
    {
        context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
        context.EnableConcurrentExecution();
        context.RegisterSyntaxNodeAction(Check, SyntaxKind.Attribute);
        context.RegisterSyntaxNodeAction(CheckDebug, SyntaxKind.InvocationExpression);
    }

    static void Check(SyntaxNodeAnalysisContext context)
    {
        var attribute = (AttributeSyntax)context.Node;
        if (attribute.ArgumentList?.Arguments.Count != 1) return;
        var model = context.SemanticModel;
        var type = model.GetSymbolInfo(attribute).Symbol?.ContainingType;
        if (type?.Name != "StaticAssertAttribute" ||
            !SymbolEqualityComparer.Default.Equals(type, model.Compilation.GetTypeByMetadataName("Inlay.StaticAssertAttribute"))) return;
        var expression = attribute.ArgumentList.Arguments[0].Expression;
        if (model.GetConstantValue(expression) is { HasValue: true, Value: false })
            context.ReportDiagnostic(Diagnostic.Create(Failed, expression.GetLocation(), expression));
    }
}
