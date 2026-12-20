using Marten;

namespace Scheduling;

public sealed record AllocateEngineer(Guid JobId, string Engineer)
{
    public bool IsValid => JobId != Guid.Empty && !string.IsNullOrWhiteSpace(Engineer);
}

public sealed record Allocation(Guid Id, string Engineer);

public static class AllocateEngineerHandler
{
    public static async Task Handle(AllocateEngineer command, IDocumentStore store)
    {
        await using var session = store.LightweightSession();
        session.Store(new Allocation(command.JobId, command.Engineer));
        await session.SaveChangesAsync();
    }
}
