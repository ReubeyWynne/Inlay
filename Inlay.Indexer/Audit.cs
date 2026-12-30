using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;

namespace Inlay.Cli;

internal static class Audit
{
    internal const string SelfComparison = "INLAY301", RepeatedCall = "INLAY302", Empty = "INLAY303", Constant = "INLAY304",
        RepeatedSetup = "INLAY305", ActsAgain = "INLAY306", Slow = "INLAY307";

    // Two similar tests are often clearer apart, and short setup is cheap to read.
    const int RepeatedTests = 3;
    const int RepeatedStatements = 5;
    // One more step after an assertion is normal in a test of a sequence.
    const int AssertionRounds = 3;

    internal sealed record Test(IndexedCheck Check, IMethodSymbol Method, MethodDeclarationSyntax Node, SemanticModel Model)
    {
        public TestSpan Span => new($"{Check.Type}.{Check.Method}", Check.Line, Check.EndLine);
    }

    /// <summary>The findings that a developer accepted with SuppressMessage and a written justification.</summary>
    public static Dictionary<string, string> Accepted(IMethodSymbol method) => Suppressions(method)
        .Where(s => !string.IsNullOrWhiteSpace(s.Reason)).DistinctBy(s => s.Code).ToDictionary(s => s.Code, s => s.Reason!);

    static IEnumerable<(string Code, string? Reason)> Suppressions(IMethodSymbol method) =>
        from attribute in method.GetAttributes().Concat(method.ContainingType.GetAttributes())
        where attribute.AttributeClass?.ToDisplayString() == "System.Diagnostics.CodeAnalysis.SuppressMessageAttribute"
        let id = attribute.ConstructorArguments.ElementAtOrDefault(1).Value as string
        where id?.StartsWith("INLAY3", StringComparison.Ordinal) == true
        select (id.Split(':')[0], attribute.NamedArguments.FirstOrDefault(a => a.Key == "Justification").Value.Value as string);

    public static Finding[] Read(IReadOnlyCollection<Test> tests)
    {
        var findings = tests.SelectMany(Assertions).Concat(tests.Select(Rounds).OfType<Finding>());
        foreach (var group in tests.GroupBy(t => (t.Method.ContainingType.ToDisplayString(), t.Check.File)))
            findings = findings.Concat(Repeats([.. group.Where(t => !t.Check.Accepted.ContainsKey(RepeatedSetup))]));
        return findings.Where(f => tests.First(t => t.Span == f.Tests[0] && t.Check.File == f.File) is var test &&
                !test.Check.Accepted.ContainsKey(f.Code))
            .Select(f => f with { Next = Unjustified(f) ? f.Next + " The suppression needs a Justification." : f.Next }).ToArray();

        bool Unjustified(Finding finding) => tests.Any(t => finding.Tests.Contains(t.Span) && t.Check.File == finding.File &&
            Suppressions(t.Method).Any(s => s.Code == finding.Code && string.IsNullOrWhiteSpace(s.Reason)));
    }

    static IEnumerable<Finding> Assertions(Test test)
    {
        var (check, _, node, model) = test;
        if (node.Body is { Statements.Count: 0 })
        {
            yield return new(Empty, check.File, check.Line, "The test body is empty.", "Assert the named behaviour or delete the test.", [test.Span]);
            yield break;
        }
        foreach (var call in node.DescendantNodes().OfType<InvocationExpressionSyntax>())
        {
            if (model.GetOperation(call) is not IInvocationOperation operation) continue;
            var target = operation.TargetMethod;
            if (target.ContainingType.ToDisplayString() is not ("Xunit.Assert" or "NUnit.Framework.Assert" or
                "NUnit.Framework.Legacy.ClassicAssert")) continue;
            var args = operation.Arguments.Where(a => !a.IsImplicit).OrderBy(a => a.Parameter?.Ordinal).ToArray();
            Finding Found(string code, string message, string next) => new(code, check.File, Line(call), message, next, [test.Span]);
            if (target.Name is "Equal" or "Same" or "AreEqual" or "AreSame" && args.Length >= 2)
            {
                var left = args[0].Value.Syntax;
                var right = args[1].Value.Syntax;
                if (SyntaxFactory.AreEquivalent(left, right))
                    yield return Found(SelfComparison, "Both sides of the assertion use the same expression.",
                        "Compare with an independent expected value.");
                else if (Initializer(left) is InvocationExpressionSyntax expected &&
                         SyntaxFactory.AreEquivalent(expected, Initializer(right)))
                    yield return Found(RepeatedCall, "Expected and actual repeat the same call.",
                        "Use an independent expected value unless the test checks determinism.");
            }
            if (args.Length > 0 && (target.Name, args[0].Value.ConstantValue) is
                ("True" or "IsTrue", { HasValue: true, Value: true }) or
                ("False" or "IsFalse", { HasValue: true, Value: false }))
                yield return Found(Constant, "The assertion condition is a passing compile-time constant.",
                    "Assert a value that the tested code produces.");
        }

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

    static Finding? Rounds(Test test)
    {
        var rounds = 0;
        var asserting = false;
        var acting = 0;
        var again = new List<int>();
        foreach (var step in Steps(test.Node))
        {
            if (Asserts(step, test.Model))
            {
                if (asserting) continue;
                asserting = true;
                if (rounds++ > 0) again.Add(acting);
            }
            else if (Acts(step, test.Model))
            {
                if (asserting) acting = Line(step);
                asserting = false;
            }
        }
        if (rounds < AssertionRounds) return null;
        return new(ActsAgain, test.Check.File, test.Check.Line,
            $"{test.Check.Method} acts again after asserting, {again.Count} times (lines {string.Join(", ", again)}).",
            "Split it by behaviour so that each failure is reported, or give SuppressMessage a Justification for the sequence.", [test.Span]);
    }

    static IEnumerable<Finding> Repeats(List<Test> tests)
    {
        var steps = tests.ToDictionary(t => t, t => Steps(t.Node)
            .Where(s => !Asserts(s, t.Model))
            .GroupBy(Shape).ToDictionary(g => g.Key, g => Line(g.First())));
        while (tests.Count >= RepeatedTests)
        {
            (List<Test> Tests, HashSet<string> Shared) best = ([], []);
            foreach (var seed in tests)
            {
                var shared = steps[seed].Keys.ToHashSet();
                var group = new List<Test> { seed };
                var rest = tests.Where(t => t != seed).ToList();
                while (rest.MaxBy(t => shared.Count(steps[t].ContainsKey)) is { } next &&
                       shared.Count(steps[next].ContainsKey) >= RepeatedStatements)
                {
                    shared.IntersectWith(steps[next].Keys);
                    group.Add(next);
                    rest.Remove(next);
                }
                if (group.Count >= RepeatedTests && group.Count * shared.Count > best.Tests.Count * best.Shared.Count)
                    best = (group, shared);
            }
            if (best.Tests.Count == 0) yield break;
            var found = best.Tests.OrderBy(t => t.Check.Line).ToArray();
            var lines = best.Shared.Select(s => steps[found[0]][s]).Order().ToArray();
            yield return new(RepeatedSetup, found[0].Check.File, found[0].Check.Line,
                $"{lines.Length} statements between lines {lines[0]} and {lines[^1]} are repeated in {found.Length} tests " +
                $"(lines {string.Join(", ", found.Select(t => t.Check.Line))}).",
                "Extract the shared setup and keep the values that differ visible in each test.", [.. found.Select(t => t.Span)]);
            tests = [.. tests.Except(best.Tests)];
        }
    }

    /// <summary>The statements that run in order. A block statement contributes its header and then its body.</summary>
    static IEnumerable<SyntaxNode> Steps(MethodDeclarationSyntax method) => method.Body is { } body ? Steps(body) : [];

    static IEnumerable<SyntaxNode> Steps(StatementSyntax statement) => statement switch
    {
        BlockSyntax block => block.Statements.SelectMany(Steps),
        UsingStatementSyntax use => Header(use.Declaration ?? (SyntaxNode?)use.Expression, use.Statement),
        ForEachStatementSyntax each => Header(each.Expression, each.Statement),
        ForStatementSyntax loop => Steps(loop.Statement),
        WhileStatementSyntax loop => Header(loop.Condition, loop.Statement),
        LockStatementSyntax locked => Steps(locked.Statement),
        IfStatementSyntax branch => Header(branch.Condition, branch.Statement).Concat(branch.Else is { } other ? Steps(other.Statement) : []),
        TryStatementSyntax attempt => Steps(attempt.Block).Concat(attempt.Catches.SelectMany(c => Steps(c.Block)))
            .Concat(attempt.Finally is { } last ? Steps(last.Block) : []),
        _ => [statement]
    };

    static IEnumerable<SyntaxNode> Header(SyntaxNode? header, StatementSyntax body) =>
        (header == null ? [] : new[] { header }).Concat(Steps(body));

    static IEnumerable<SyntaxNode> Executed(SyntaxNode step) => step is LocalFunctionStatementSyntax ? [] :
        step.DescendantNodesAndSelf(n => n is not AnonymousFunctionExpressionSyntax);

    static IEnumerable<IMethodSymbol> Calls(SyntaxNode step, SemanticModel model) => Executed(step)
        .OfType<InvocationExpressionSyntax>().Select(c => model.GetSymbolInfo(c).Symbol).OfType<IMethodSymbol>();

    static bool Asserts(SyntaxNode step, SemanticModel model) => Calls(step, model).Any(m =>
        m.Name.StartsWith("Assert", StringComparison.Ordinal) || m.ContainingType.ToDisplayString() is
            "Xunit.Assert" or "NUnit.Framework.Assert" or "NUnit.Framework.Legacy.ClassicAssert" or "TUnit.Assertions.Assert");

    static bool Acts(SyntaxNode step, SemanticModel model) =>
        Calls(step, model).Any(m => !Platform(m) && !Extracts(m, model)) ||
        Executed(step).OfType<AwaitExpressionSyntax>().Any(a =>
            model.GetSymbolInfo(a.Expression).Symbol is not IMethodSymbol m || Platform(m) && !ReadsContent(m));

    static bool Platform(IMethodSymbol method)
    {
        var ns = method.ContainingNamespace;
        while (ns is { IsGlobalNamespace: false, ContainingNamespace.IsGlobalNamespace: false }) ns = ns.ContainingNamespace;
        return ns?.Name is "System" or "Microsoft" or "Xunit" or "NUnit" or "TUnit";
    }

    static bool ReadsContent(IMethodSymbol method) => method.ContainingNamespace.ToDisplayString() is "System.IO" or "System.Net.Http.Json" ||
        method.ContainingType.ToDisplayString() == "System.Net.Http.HttpContent";

    /// <summary>A helper in the test project that takes text apart reads the last result instead of acting again.</summary>
    static bool Extracts(IMethodSymbol method, SemanticModel model) =>
        method is { IsStatic: true, IsAsync: false, Parameters: [{ Type.SpecialType: SpecialType.System_String }, ..] } &&
        SymbolEqualityComparer.Default.Equals(method.ContainingAssembly, model.Compilation.Assembly);

    /// <summary>The tokens of a statement without its literal values, so that setup that differs only in a value matches.</summary>
    static string Shape(SyntaxNode step) => string.Join(' ', step.DescendantTokens().Select(t =>
        t.Parent is LiteralExpressionSyntax || t.IsKind(SyntaxKind.InterpolatedStringTextToken) ? "_" : t.Text));

    static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;
}
