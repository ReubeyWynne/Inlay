public record Slot(string Site, string Role, int Day, int Required, int Available)
{
    public int Variance => Available - Required;
}

public record Plan(Guid Id, DateOnly Monday, int Revision, Slot[] Slots)
{
    public static DateOnly WeekOf(DateOnly date) => date.AddDays(-(((int)date.DayOfWeek + 6) % 7));
    public static Guid Key(DateOnly monday) => new(monday.DayNumber, 0, 0, new byte[8]);

    public static Plan Example(DateOnly monday)
    {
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
        return new(Key(monday), monday, 0, slots.ToArray());
    }

    public Plan Edit(EditSlot edit)
    {
        if (edit.Monday != Monday || edit.Revision != Revision)
            throw new StalePlanException();
        if ((uint)edit.Index >= Slots.Length || edit.Required is < 0 or > 999 || edit.Available is < 0 or > 999)
            throw new ArgumentOutOfRangeException(nameof(edit));
        var updated = Slots.ToArray();
        updated[edit.Index] = updated[edit.Index] with { Required = edit.Required, Available = edit.Available };
        return this with { Revision = Revision + 1, Slots = updated };
    }
}

public record EditSlot(DateOnly Monday, int Revision, int Index, int Required, int Available);
public class StalePlanException : Exception;
