using Marten;
using Scheduling;
using Wolverine;

var builder = WebApplication.CreateBuilder(args);
builder.Host.UseWolverine(options => options.Discovery.IncludeAssembly(typeof(AllocateEngineer).Assembly));
builder.Services.AddMarten(options =>
    options.Connection(builder.Configuration.GetConnectionString("Scheduling")!));

var app = builder.Build();
app.MapPost("/allocations", async (AllocateEngineer command, IMessageBus bus) =>
{
    if (!command.IsValid) return Results.BadRequest();
    await bus.InvokeAsync(command);
    return Results.NoContent();
});
app.Run();
