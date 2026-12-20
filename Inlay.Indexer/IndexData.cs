namespace Inlay.Cli;

internal sealed record Subject(string Project, string Type, string Name, string Id);

internal sealed record IndexedCheck(string Runner, string Type, string Method, string File, int Line, string Kind, int[] Subjects);

internal sealed record IndexData(Subject[] Subjects, IndexedCheck[] Checks);
