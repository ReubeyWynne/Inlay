using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Hyper;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

public class BoardTests
{
    [Fact]
    public async Task CompiledBoardRendersEverySlot()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHyper(options =>
        {
            options.CompiledTemplates = true;
            options.VerifyTemplates = true;
            options.ShowLayoutErrorDetails = true;
        });
        await using var provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext { RequestServices = provider };
        using var body = new MemoryStream();
        context.Response.Body = body;
        var plan = WeeklyBoard.Create(Plan.Opening(new DateOnly(2031, 2, 3)));
        IResult page = new Board(plan);
        Assert.IsAssignableFrom<ITemplated>(page);
        await page.ExecuteAsync(context);
        var html = Encoding.UTF8.GetString(body.ToArray());
        if (context.Response.StatusCode != StatusCodes.Status200OK)
        {
            var start = html.IndexOf("Layout error:", StringComparison.Ordinal);
            var reason = start < 0 ? "Rendering failed" : System.Net.WebUtility.HtmlDecode(html[start..].Split('<')[0]);
            Assert.Fail($"Board returned HTTP {context.Response.StatusCode}. {reason}");
        }
        Assert.Equal(plan.Slots.Length, html.Split("action=\"/edit\"").Length - 1);
    }
}
