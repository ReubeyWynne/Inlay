namespace Inlay.Cli;

internal sealed record Subject(string Project, string Type, string Name, string Id);

internal sealed record IndexedCheck(string Runner, string Type, string Method, string File, int Line, string Kind, int[] Subjects)
{
    public int EndLine { get; init; } = int.MaxValue;
    public Dictionary<string, string> Accepted { get; init; } = [];
}

internal sealed record TestSpan(string Check, int Line, int EndLine);

/// <summary>What a test costs or hides, and what to do about it. The first test owns the finding.</summary>
internal sealed record Finding(string Code, string File, int Line, string Message, string Next, TestSpan[] Tests);

internal sealed record IndexData(Subject[] Subjects, IndexedCheck[] Checks, Finding[] Findings);
