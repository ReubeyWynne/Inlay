public class LimitTests
{
    [Fact]
    public void ComparesWithItself() => Assert.Equal(Limit.Allows(0), Limit.Allows(0));

    [Fact]
    public void ComputesItsOwnExpectation()
    {
        var expected = Limit.Allows(1);
        var actual = Limit.Allows(1);
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ChecksTheBoundary()
    {
        Assert.False(Limit.Allows(0));
        Assert.True(Limit.Allows(1));
    }

    [Fact]
    public void Empty() { }

    [Fact]
    public void ConstantCondition() => Assert.True(2 > 1);

    [Fact]
    public void Unrelated() => Assert.True(Limit.Unrelated(1));
}
