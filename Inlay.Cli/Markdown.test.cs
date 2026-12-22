namespace Inlay.Cli;

public class MarkdownTests
{
    [Fact]
    public void LinksFromNestedDocumentsAndEscapesUserText()
    {
        var root = Environment.CurrentDirectory;
        var example = new Behaviour("Site", "Assembly", "xunit", "example", "SiteTests", "Loads",
            "A #1/Site.test.cs", 21, [], [], [], ["Docker"], "Read | <title>\n[v2]", 1, []);
        var markdown = Markdown.Render([example], root, Path.Combine(root, "docs", "guide.md"));
        Assert.Contains(@"Read \| &lt;title&gt; \[v2\]", markdown);
        Assert.Contains("[Site.test.cs:21](../A%20%231/Site.test.cs#L21)", markdown);
        Assert.Contains("**Requires** Docker", markdown);
        Assert.DoesNotContain(root + Path.DirectorySeparatorChar, markdown);
    }
}
