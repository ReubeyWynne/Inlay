public record WeeklyBoard(Guid Id, DateOnly Monday, int Revision, Slot[] Slots, int Required, int Covered)
{
    public int OpenShifts => Required - Covered;
    public int Coverage => Required == 0 ? 100 : Covered * 100 / Required;

    public IEnumerable<Slot> DonorsFor(Slot target) =>
        Slots.Where(source => source.TransferLimitTo(target) > 0);

    public static WeeklyBoard Create(WeekOpened opened) =>
        Project(opened.Monday, 0, opened.Slots);

    public WeeklyBoard Apply(StaffingAdjusted e) =>
        Project(Monday, Revision + 1, e.ApplyTo(Slots));

    public WeeklyBoard Apply(StaffTransferred e) =>
        Project(Monday, Revision + 1, e.ApplyTo(Slots));

    private static WeeklyBoard Project(DateOnly monday, int revision, Slot[] slots) =>
        new(Plan.Key(monday), monday, revision, slots, slots.Sum(s => s.Required),
            slots.Sum(s => Math.Min(s.Required, s.Available)));
}
