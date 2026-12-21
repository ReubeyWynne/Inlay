using JasperFx;
using Marten;

public enum EditResult { Saved, Invalid, Stale }

public static class EditSlotHandler
{
    public static async Task<EditResult> Handle(EditSlot change, IDocumentSession db)
    {
        var current = await db.LoadAsync<Plan>(Plan.Key(change.Monday));
        try
        {
            var next = (current ?? Plan.Example(change.Monday)).Edit(change);
            if (current == null) db.Insert(next);
            else db.Update(next);
            await db.SaveChangesAsync();
            return EditResult.Saved;
        }
        catch (ArgumentOutOfRangeException) { return EditResult.Invalid; }
        catch (Exception ex) when (ex is StalePlanException or ConcurrencyException or DocumentAlreadyExistsException)
        {
            return EditResult.Stale;
        }
    }
}
