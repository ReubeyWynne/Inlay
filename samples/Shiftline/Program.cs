using JasperFx.Events;
using JasperFx.Events.Projections;
using JasperFx;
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
    options.Projections.LiveStreamAggregation<Plan>();
    options.Projections.Snapshot<WeeklyBoard>(SnapshotLifecycle.Inline);
}).IntegrateWithWolverine().UseLightweightSessions();
builder.Host.UseWolverine();

var app = builder.Build();
app.UseStaticFiles();
app.UseScriptNonces();
app.UseHyperCsrf();
app.MapHyperAssets();

app.MapGet("/", async Task<IResult> (string? week, IMessageBus bus) =>
{
    var date = DateOnly.FromDateTime(DateTime.UtcNow);
    if (week != null && !ParseDate(week, out date)) return Results.BadRequest("Invalid week");
    var monday = Plan.WeekOf(date);
    return new Board(await bus.InvokeAsync<WeeklyBoard>(new GetWeeklyBoard(monday)));
});

app.MapPost("/edit", (HttpRequest request, IMessageBus bus) => Submit(request, bus, false));
app.MapPost("/transfer", (HttpRequest request, IMessageBus bus) => Submit(request, bus, true));
app.Run();

static async Task<IResult> Submit(HttpRequest request, IMessageBus bus, bool transfer)
{
    if (!request.HasFormContentType) return Results.BadRequest();
    var form = await request.ReadFormAsync();
    if (!ParseDate(form["monday"], out var monday) || monday.DayOfWeek != DayOfWeek.Monday ||
        !int.TryParse(form["day"], out var day) || !int.TryParse(form["revision"], out var revision))
        return Results.BadRequest("Invalid staffing change");

    var target = new SlotKey(form["site"].ToString(), form["role"].ToString(), day);
    StaffingChange command;
    if (transfer)
        command = new TransferStaff(monday, revision, target, target with { Site = form["source"].ToString() }, 1);
    else if (int.TryParse(form["required"], out var required) && int.TryParse(form["available"], out var available))
        command = new EditSlot(monday, revision, target, required, available);
    else return Results.BadRequest("Invalid staffing counts");

    try
    {
        await bus.InvokeAsync(command);
        return Results.Redirect($"/?week={monday:yyyy-MM-dd}");
    }
    catch (InvalidStaffingException) { return Results.BadRequest("Invalid staffing change"); }
    catch (Exception ex) when (ex is StalePlanException or ConcurrencyException or ExistingStreamIdCollisionException)
    {
        return Results.Conflict("This week has changed. Reload the plan and retry.");
    }
}

static bool ParseDate(string? value, out DateOnly date) =>
    DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date)
    && date.Year is > 1 and < 9999;
