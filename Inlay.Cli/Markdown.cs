using System.Net;
using System.Text.RegularExpressions;

namespace Inlay.Cli;

internal static class Markdown
{
    static string Escape(string value) =>
        Regex.Replace(WebUtility.HtmlEncode(value).ReplaceLineEndings(" "), @"[\\`*_\[\]~|]", @"\$0");

    public static string Render(Behaviour[] rows, string root, string? output)
    {
        var directory = output == null ? root : Path.GetDirectoryName(Path.GetFullPath(output))!;
        var lines = new List<string>();
        foreach (var project in rows.GroupBy(c => c.Project).OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (lines.Count > 0) lines.Add("");
            string Local(string name) => name.StartsWith(project.Key + ".", StringComparison.Ordinal)
                ? name[(project.Key.Length + 1)..] : name;
            lines.Add("# " + Escape(project.Key));
            lines.Add("");
            var count = project.All(c => c.Cases != null) ? $" · {project.Sum(c => c.Cases)} cases" : "";
            lines.Add($"**{project.Count()} examples{count}** · Discovered from source");
            foreach (var group in project.GroupBy(Inspection.Heading).OrderBy(g => g.Key, StringComparer.Ordinal))
            {
                lines.Add("");
                lines.Add("## " + Escape(group.Key));
                lines.Add("");
                lines.Add("| Behaviour | Source |");
                lines.Add("| --- | --- |");
                foreach (var check in group)
                {
                    var path = Path.GetRelativePath(directory, Path.Combine(root, check.File));
                    var url = string.Join("/", path.Split(Path.DirectorySeparatorChar).Select(Uri.EscapeDataString));
                    var label = Escape(Path.GetFileName(check.File));
                    lines.Add($"| {Escape(check.Description)} | [{label}:{check.Line}]({url}#L{check.Line}) |");
                }
                lines.Add("");
                lines.Add("<details>");
                lines.Add("<summary>Verification details</summary>");
                lines.Add("");
                Add("Frameworks", group.Select(c => c.Framework switch
                {
                    "xunit" => "xUnit", "nunit" => "NUnit", "tunit" => "TUnit", _ => c.Framework
                }).Concat(group.Any(c => c.Feature != null) ? ["Bobcat"] : []));
                Add("Fixtures", group.SelectMany(c => c.Fixtures).Select(f => $"{Local(f.Type)} ({f.Lifetime})"));
                Add("Requires", group.SelectMany(c => c.Requires));
                Add("Categories", group.SelectMany(c => c.Categories));
                var subjects = group.SelectMany(c => c.Associations).Where(a => a.Association == "explicit")
                    .GroupBy(a => a.Id.StartsWith("T:", StringComparison.Ordinal) ? a.Subject :
                        a.Subject[..a.Subject.LastIndexOf('.')]).OrderBy(g => g.Key, StringComparer.Ordinal).ToArray();
                if (subjects.Length > 0) lines.Add("- **Explicit subjects**");
                foreach (var subject in subjects)
                {
                    var members = subject.Where(a => a.Subject != subject.Key).Select(a => a.Subject[(subject.Key.Length + 1)..])
                        .Distinct().Order(StringComparer.Ordinal);
                    var names = string.Join(", ", members);
                    lines.Add("  - " + Escape(Local(subject.Key)) + (names.Length == 0 ? "" : " — " + Escape(names)));
                }
                lines.Add("");
                lines.Add("</details>");
            }
        }
        return string.Join("\n", lines);

        void Add(string title, IEnumerable<string> values)
        {
            var text = string.Join(", ", values.Distinct().Order(StringComparer.Ordinal).Select(Escape));
            if (text.Length > 0) lines.Add($"- **{title}** {text}");
        }
    }
}
