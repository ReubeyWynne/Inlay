using Hyper;
using Marten;
using Wolverine;
using Wolverine.Marten;
using System.Globalization;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddHyper(options =>
{
    options.AddStylesheet("/board.css");
    options.VerifyTemplates = builder.Environment.IsDevelopment();
});
builder.Services.AddMarten(options =>
{
    options.Connection(builder.Configuration.GetConnectionString("Plans")
        ?? "Host=localhost;Port=5448;Database=shiftline;Username=postgres;Password=shiftline");
    options.Schema.For<Plan>().UseOptimisticConcurrency(true);
}).IntegrateWithWolverine().UseLightweightSessions();
builder.Host.UseWolverine();

var app = builder.Build();
app.UseStaticFiles();
app.UseScriptNonces();
app.UseHyperCsrf();
app.MapHyperAssets();

app.MapGet("/", async Task<IResult> (string? week, IQuerySession db) =>
{
    var date = DateOnly.FromDateTime(DateTime.UtcNow);
    if (week != null && !ParseDate(week, out date)) return Results.BadRequest("Invalid week");
    var monday = Plan.WeekOf(date);
    return new Board(await db.LoadAsync<Plan>(Plan.Key(monday)) ?? Plan.Example(monday));
});

app.MapPost("/edit", async Task<IResult> (HttpRequest request, IMessageBus bus) =>
{
    if (!request.HasFormContentType) return Results.BadRequest();
    var form = await request.ReadFormAsync();
    if (!ParseDate(form["monday"], out var monday) || monday.DayOfWeek != DayOfWeek.Monday ||
        !int.TryParse(form["index"], out var index) || !int.TryParse(form["revision"], out var revision) ||
        !int.TryParse(form["required"], out var required) || !int.TryParse(form["available"], out var available))
        return Results.BadRequest("Invalid staffing change");
    var result = await bus.InvokeAsync<EditResult>(new EditSlot(monday, revision, index, required, available));
    return result switch
    {
        EditResult.Saved => Results.Redirect($"/?week={monday:yyyy-MM-dd}"),
        EditResult.Stale => Results.Conflict("This week has changed. Reload the plan and retry."),
        _ => Results.BadRequest("Use a valid slot and staffing counts from 0 to 999.")
    };
});
app.Run();

static bool ParseDate(string? value, out DateOnly date) =>
    DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
    && date.Year is > 1 and < 9999;
