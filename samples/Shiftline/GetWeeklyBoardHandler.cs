using Wolverine.Persistence;

public record GetWeeklyBoard(DateOnly Monday)
{
    public Guid Id => Plan.Key(Monday);
}

public static class GetWeeklyBoardHandler
{
    public static WeeklyBoard Handle(GetWeeklyBoard query, [Entity] WeeklyBoard? board) =>
        board ?? WeeklyBoard.Create(Plan.Opening(query.Monday));
}
