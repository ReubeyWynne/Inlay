using System;
using System.Linq;
using Xunit;

public class PlanTests
{
    readonly Plan plan = Plan.Create(Plan.Opening(new(2026, 12, 28)));

    [Fact]
    public void SundayBelongsToPreviousYear() =>
        Assert.Equal(plan.Monday, Plan.WeekOf(new(2027, 1, 3)));

    [Fact]
    public void EditPreservesSnapshotAndRejectsReplay()
    {
        var change = new EditSlot(plan.Monday, 0, plan.Slots[2].Key, 20, 0);
        var events = StaffingHandler.Handle(change, null).ToArray();
        Assert.Equal(2, events.Length);
        var opened = Assert.IsType<WeekOpened>(events[0]);
        var adjusted = Assert.IsType<StaffingAdjusted>(events[1]);
        var next = Plan.Create(opened).Apply(adjusted);
        var board = WeeklyBoard.Create(opened).Apply(adjusted);
        Assert.Equal(next.Slots, board.Slots);
        Assert.Equal(next.Revision, board.Revision);
        Assert.Equal(-20, next.Slots[2].Variance);
        Assert.NotEqual(0, plan.Slots[2].Available);
        Assert.Equal(1, next.Revision);
        Assert.Throws<StalePlanException>(() => Plan.Decide(next, change));
    }

    [Theory]
    [InlineData(-1, 5, 6)]
    [InlineData(7, 5, 6)]
    [InlineData(1, -1, 6)]
    [InlineData(1, 5, 1000)]
    public void RejectsInvalidInput(int day, int required, int available) =>
        Assert.Throws<InvalidStaffingException>(() => Plan.Decide(plan,
            new EditSlot(plan.Monday, 0, plan.Slots[0].Key with { Day = day }, required, available)));

    private Plan Roster() => plan with { Slots = [
        new("North", "Operators", 0, 5, 7),
        new("East", "Operators", 0, 5, 2),
        new("East", "Operators", 1, 5, 9),
        new("East", "Technicians", 0, 5, 9),
        new("West", "Operators", 0, 5, 4)
    ] };

    [Fact]
    public void LoanUsesOnlyMatchingSurplusAndChangesBothSitesOnce()
    {
        var week = Roster();
        var target = week.Slots[1];
        var board = WeeklyBoard.Create(new WeekOpened(week.Monday, week.Slots));
        var source = Assert.Single(board.DonorsFor(target));
        var move = new TransferStaff(week.Monday, 0, target.Key, source.Key, 2);
        var transferred = Assert.IsType<StaffTransferred>(Assert.Single(StaffingHandler.Handle(move, week)));
        var next = week.Apply(transferred);
        var updated = board.Apply(transferred);
        Assert.Equal(next.Slots, updated.Slots);
        Assert.Equal(4, board.OpenShifts);
        Assert.Equal(2, updated.OpenShifts);
        Assert.Equal(5, next.Slots[0].Available);
        Assert.Equal(4, next.Slots[1].Available);
        Assert.Equal(week.Slots.Sum(s => s.Available), next.Slots.Sum(s => s.Available));
        Assert.Empty(updated.DonorsFor(next.Slots[1]));
        Assert.Equal(1, next.Revision);
        Assert.Throws<StalePlanException>(() => Plan.Decide(next, move));
    }

    [Theory]
    [InlineData(0, 1, 0)]
    [InlineData(0, 1, -1)]
    [InlineData(0, 1, 3)]
    [InlineData(0, 4, 2)]
    [InlineData(2, 4, 1)]
    [InlineData(3, 4, 1)]
    [InlineData(0, 0, 1)]
    public void RejectsIneligibleTransfers(int source, int target, int count)
    {
        var week = Roster();
        Assert.Throws<InvalidStaffingException>(() => Plan.Decide(week, new TransferStaff(
            week.Monday, 0, week.Slots[target].Key, week.Slots[source].Key, count)));
    }

    [Fact]
    public void InvalidFirstCommandCannotOpenAWeek()
    {
        var edit = new EditSlot(plan.Monday, 0, plan.Slots[0].Key, 1, 2);
        Assert.Throws<InvalidStaffingException>(() => Plan.Decide(null, edit with { Monday = plan.Monday.AddDays(1) }));
        Assert.Throws<StalePlanException>(() => Plan.Decide(null, edit with { Revision = 1 }));
        Assert.Throws<InvalidStaffingException>(() => Plan.Decide(null, edit with { Available = -1 }));
    }
}
