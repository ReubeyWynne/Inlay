using System;
using System.Threading.Tasks;
using Alba;
using Marten;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Testcontainers.PostgreSql;

namespace Scheduling;

public sealed class SchedulingFixture : IAsyncLifetime
{
    readonly PostgreSqlContainer database = new PostgreSqlBuilder("postgres:16-alpine").Build();

    public IAlbaHost Host { get; private set; } = null!;

    public async ValueTask InitializeAsync()
    {
        await database.StartAsync();
        Host = await AlbaHost.For<AllocateEngineer>(builder =>
            builder.UseSetting("ConnectionStrings:Scheduling", database.GetConnectionString()));
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            if (Host != null) await Host.DisposeAsync();
        }
        finally
        {
            await database.DisposeAsync();
        }
    }
}

public sealed class AllocationTests(SchedulingFixture app) : IClassFixture<SchedulingFixture>
{
    [Fact, Verifies(typeof(AllocateEngineerHandler), nameof(AllocateEngineerHandler.Handle))]
    public async Task AllocationPersistsTheEngineer()
    {
        var command = new AllocateEngineer(Guid.NewGuid(), "Ada");
        await app.Host.Scenario(s =>
        {
            s.Post.Json(command).ToUrl("/allocations");
            s.StatusCodeShouldBe(204);
        });

        await using var query = app.Host.Services.GetRequiredService<IDocumentStore>().QuerySession();
        var saved = await query.LoadAsync<Allocation>(command.JobId, TestContext.Current.CancellationToken);
        Assert.Equal(new Allocation(command.JobId, "Ada"), saved);
    }

    [Fact]
    public async Task MissingEngineerReturnsBadRequest()
    {
        await app.Host.Scenario(s =>
        {
            s.Post.Json(new AllocateEngineer(Guid.NewGuid(), " ")).ToUrl("/allocations");
            s.StatusCodeShouldBe(400);
        });
    }
}
