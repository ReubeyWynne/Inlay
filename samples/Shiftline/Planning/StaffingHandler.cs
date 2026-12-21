using Wolverine.Persistence.EventSourcing;

public static class StaffingHandler
{
    public static EventsToAppend Handle(EditSlot change, [WriteModel] Plan? plan) =>
        [.. Plan.Decide(plan, change)];

    public static EventsToAppend Handle(TransferStaff change, [WriteModel] Plan? plan) =>
        [.. Plan.Decide(plan, change)];
}
