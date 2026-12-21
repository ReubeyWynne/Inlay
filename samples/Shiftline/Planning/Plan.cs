public record Slot(string Site, string Role, int Day, int Required, int Available)
{
    public SlotKey Key => new(Site, Role, Day);
    public int TransferLimitTo(Slot target) =>
        Site != target.Site && Role == target.Role && Day == target.Day
            ? Math.Max(0, Math.Min(Variance, -target.Variance))
            : 0;

    public int Variance => Available - Required;
}

public record Plan(Guid Id, DateOnly Monday, int Revision, Slot[] Slots)
{
    public static DateOnly WeekOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    public static Guid Key(DateOnly monday) => new(monday.DayNumber, 0, 0, new byte[8]);

    public static WeekOpened Opening(DateOnly monday)
    {
        if (monday.DayOfWeek != DayOfWeek.Monday || monday.Year is <= 1 or >= 9999)
            throw new InvalidStaffingException();
        string[] sites = ["North Terminal", "East Depot", "Harbour Point"];
        string[] roles = ["Operators", "Technicians", "Supervisors"];
        var slots = new List<Slot>();
        var random = new Random(monday.DayNumber);
        foreach (var site in sites)
        foreach (var role in roles)
        for (var day = 0; day < 7; day++)
        {
            var demand = (role switch { "Operators" => 24, "Technicians" => 10, _ => 5 })
                + random.Next(4) - (day >= 5 ? 3 : 0);
            slots.Add(new(site, role, day, demand, Math.Max(0, demand + random.Next(-3, 4))));
        }
        return new(monday, slots.ToArray());
    }

    public static Plan Create(WeekOpened opened) =>
        new(Key(opened.Monday), opened.Monday, 0, opened.Slots);

    public static IStaffingEvent[] Decide(Plan? current, StaffingChange change)
    {
        if (current is not null) return [current.Decide(change)];
        var opening = Opening(change.Monday);
        return [opening, Create(opening).Decide(change)];
    }

    private IStaffingEvent Decide(StaffingChange change)
    {
        if (change.Monday != Monday || change.Revision != Revision)
            throw new StalePlanException();
        var target = Find(change.Target);
        switch (change)
        {
            case EditSlot edit when edit.Required is >= 0 and <= 999 && edit.Available is >= 0 and <= 999:
                return new StaffingAdjusted(edit.Target, edit.Required, edit.Available);
            case TransferStaff transfer:
                var source = Find(transfer.Source);
                if (transfer.Count <= 0 || transfer.Count > source.TransferLimitTo(target))
                    throw new InvalidStaffingException();
                return new StaffTransferred(transfer.Source, transfer.Target, transfer.Count);
            default:
                throw new InvalidStaffingException();
        }
    }

    private Slot Find(SlotKey key) =>
        Slots.SingleOrDefault(slot => slot.Key == key) ?? throw new InvalidStaffingException();

    public Plan Apply(StaffingAdjusted e) =>
        this with { Revision = Revision + 1, Slots = e.ApplyTo(Slots) };

    public Plan Apply(StaffTransferred e) =>
        this with { Revision = Revision + 1, Slots = e.ApplyTo(Slots) };
}

public record SlotKey(string Site, string Role, int Day);
public abstract record StaffingChange(DateOnly Monday, int Revision, SlotKey Target)
{
    public Guid Id => Plan.Key(Monday);
}
public record EditSlot(DateOnly Monday, int Revision, SlotKey Target, int Required, int Available)
    : StaffingChange(Monday, Revision, Target);
public record TransferStaff(DateOnly Monday, int Revision, SlotKey Target, SlotKey Source, int Count)
    : StaffingChange(Monday, Revision, Target);
public class InvalidStaffingException : Exception;
public class StalePlanException : Exception;
