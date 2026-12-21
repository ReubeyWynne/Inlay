public interface IStaffingEvent;

public record WeekOpened(DateOnly Monday, Slot[] Slots) : IStaffingEvent;

public record StaffingAdjusted(SlotKey Target, int Required, int Available) : IStaffingEvent
{
    public Slot[] ApplyTo(Slot[] slots) => slots.Select(slot => slot.Key == Target
        ? slot with { Required = Required, Available = Available }
        : slot).ToArray();
}

public record StaffTransferred(SlotKey Source, SlotKey Target, int Count) : IStaffingEvent
{
    public Slot[] ApplyTo(Slot[] slots) => slots.Select(slot =>
        slot.Key == Source ? slot with { Available = slot.Available - Count } :
        slot.Key == Target ? slot with { Available = slot.Available + Count } :
        slot).ToArray();
}
