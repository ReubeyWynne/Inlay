using System;
using Xunit;

public class PlanTests
{
    readonly Plan plan = Plan.Example(new(2026, 12, 28));

    [Fact]
    public void SundayBelongsToPreviousYear() =>
        Assert.Equal(plan.Monday, Plan.WeekOf(new(2027, 1, 3)));

    [Fact]
    public void EditPreservesSnapshotAndRejectsReplay()
    {
        var change = new EditSlot(plan.Monday, 0, 2, 20, 0);
        var next = plan.Edit(change);
        Assert.Equal(-20, next.Slots[2].Variance);
        Assert.NotEqual(0, plan.Slots[2].Available);
        Assert.Equal(1, next.Revision);
        Assert.Throws<StalePlanException>(() => next.Edit(change));
    }

    [Theory]
    [InlineData(-1, 5, 6)]
    [InlineData(63, 5, 6)]
    [InlineData(1, -1, 6)]
    [InlineData(1, 5, 1000)]
    public void RejectsInvalidInput(int index, int required, int available) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => plan.Edit(new(plan.Monday, 0, index, required, available)));
}
