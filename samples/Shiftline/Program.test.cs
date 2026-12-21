using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using AngleSharp.Html.Parser;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Testcontainers.PostgreSql;
using Xunit;
using Form = System.Collections.Generic.Dictionary<string, string>;

public sealed class ShiftlineFixture : WebApplicationFactory<Board>, IAsyncLifetime
{
    private readonly PostgreSqlContainer postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();

    public async ValueTask InitializeAsync()
    {
        ClientOptions.AllowAutoRedirect = false;
        await postgres.StartAsync(TestContext.Current.CancellationToken);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) =>
        builder.UseSetting("ConnectionStrings:Plans", postgres.GetConnectionString())
            .UseSetting("Logging:LogLevel:Default", "Critical");

    protected override void ConfigureClient(HttpClient client)
    {
        base.ConfigureClient(client);
        client.DefaultRequestHeaders.Add("Origin", client.BaseAddress!.GetLeftPart(System.UriPartial.Authority));
    }

    public override async ValueTask DisposeAsync()
    {
        try { await base.DisposeAsync(); }
        finally { await postgres.DisposeAsync(); }
    }
}

public class ProgramTests(ShiftlineFixture app) : IClassFixture<ShiftlineFixture>
{
    [Fact]
    public async Task ConcurrentTransfersCommitOnceOnNewAndExistingWeeks()
    {
        using var client = app.CreateClient();
        await ExerciseTransfer(client, 0);
        await ExerciseTransfer(client, 3);
    }

    private static async Task ExerciseTransfer(HttpClient client, int revision)
    {
        var (rows, move) = await Read(client);
        Form Find(Form[] edits, string site) => edits.Single(row =>
            row["site"] == site && row["role"] == move["role"] && row["day"] == move["day"]);

        var source = Find(rows, move["source"]);
        var target = Find(rows, move["site"]);
        Assert.Equal(revision.ToString(), move["revision"]);
        Assert.Equal(HttpStatusCode.BadRequest,
            await Post(client, "/edit", new(target) { ["required"] = "-1" }));
        Assert.Equal(HttpStatusCode.BadRequest,
            await Post(client, "/transfer", new(move) { ["source"] = move["site"] }));

        var results = await Task.WhenAll(Post(client, "/transfer", move), Post(client, "/transfer", move));
        Assert.Contains(HttpStatusCode.Found, results);
        Assert.Contains(HttpStatusCode.Conflict, results);
        Assert.Equal(HttpStatusCode.Conflict, await Post(client, "/transfer", move));
        Assert.Equal(HttpStatusCode.Conflict, await Post(client, "/edit", target));

        var (updated, _) = await Read(client);
        var donor = Find(updated, source["site"]);
        var recipient = Find(updated, target["site"]);
        Assert.Equal((revision + 1).ToString(), recipient["revision"]);
        Assert.Equal(int.Parse(source["available"]) - 1, int.Parse(donor["available"]));
        Assert.Equal(int.Parse(target["available"]) + 1, int.Parse(recipient["available"]));

        donor["available"] = source["available"];
        Assert.Equal(HttpStatusCode.Found, await Post(client, "/edit", donor));
        var refreshed = Find((await Read(client)).Rows, target["site"]);
        refreshed["available"] = target["available"];
        Assert.Equal(HttpStatusCode.Found, await Post(client, "/edit", refreshed));
        var (restored, _) = await Read(client);
        Assert.Equal(source["available"], Find(restored, source["site"])["available"]);
        Assert.Equal(target["available"], Find(restored, target["site"])["available"]);
    }

    private const string Week = "/?week=2031-02-03";

    private static async Task<(Form[] Rows, Form Move)> Read(HttpClient client)
    {
        using var page = new HtmlParser().ParseDocument(await client.GetStringAsync(Week, TestContext.Current.CancellationToken));
        IEnumerable<Form> Forms(string action) => page.QuerySelectorAll($"form[action='{action}']")
            .Select(form => form.QuerySelectorAll("input[name]").ToDictionary(
                field => field.GetAttribute("name")!, field => field.GetAttribute("value")!));

        var rows = Forms("/edit").ToArray();
        Assert.Equal(63, rows.Length);
        return (rows, Forms("/transfer").First());
    }

    private static async Task<HttpStatusCode> Post(HttpClient client, string path, Form fields)
    {
        using var content = new FormUrlEncodedContent(fields);
        using var response = await client.PostAsync(path, content, TestContext.Current.CancellationToken);
        if (response.StatusCode == HttpStatusCode.Found)
            Assert.Equal(Week, response.Headers.Location?.OriginalString);
        return response.StatusCode;
    }
}
