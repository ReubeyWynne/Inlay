using Hyper;
using static Hyper.Widgets;

public sealed partial record Board(WeeklyBoard Plan) : Page
{
    public override string Title => "Shiftline · Weekly plan";

    private static readonly string[] Days = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];
    private string[] Sites => Plan.Slots.Select(s => s.Site).Distinct().ToArray();
    private string[] Roles => Plan.Slots.Select(s => s.Role).Distinct().ToArray();

    protected override Widget Scaffold()
    {
        var weekEnd = Plan.Monday.AddDays(6);
        var shortfall = Plan.OpenShifts;
        return Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 22, children: [
            Header(),
            Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 18, children: [
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 14, children: [
                    Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: [
                        Text("WEEKLY PLAN").Class("eyebrow"),
                        Text($"{Plan.Monday:MMMM d} — {weekEnd:MMMM d, yyyy}").Class("board-title"),
                    ]).Class("week-heading"),
                    Expanded(WeekNav()),
                    Text($"Revision {Plan.Revision}").Class("revision"),
                ]).Class("board-toolbar"),
                Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 12, children: [
                    Metric("PLANNED COVERAGE", $"{Plan.Coverage}%", $"{Plan.Covered} of {Plan.Required} shifts covered", "coverage"),
                    Metric("OPEN SHIFTS", shortfall.ToString(), shortfall == 0 ? "All shifts covered" : "Across all locations", shortfall == 0 ? "good" : "alert"),
                    Metric("LOCATIONS", Sites.Length.ToString("00"), string.Join(" · ", Sites), "sites"),
                ]).Class("metrics"),
                Legend(),
                Schedule(),
            ]).Class("board-card"),
            Text("Shiftline  /  Operations planning").Class("board-foot"),
        ]).Class("shiftline").Signals("{}", ifMissing: true);
    }

    private Widget Header() => Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 22, children: [
        Link("/", Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
            Container(Text("S")).Class("brand-mark"),
            Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 1, children: [Text("shiftline").Class("brand-name"), Text("WORKFORCE OPERATIONS").Class("brand-caption")]),
        ])).Class("brand-link"),
        Row(mainAxisSize: MainAxisSize.Min, spacing: 5, children: [
            Link("/", Text("Planning")).Class("top-link active"),
        ]).Class("top-nav"),
        Expanded(SizedBox()),
        Container(Text("AM")).Class("avatar"),
    ]).Class("app-header");

    private Widget WeekNav() => Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 6, children: [
        Link($"/?week={Plan.Monday.AddDays(-7):yyyy-MM-dd}", Text("←")).Class("week-arrow").Attr("aria-label", "Previous week"),
        Link("/", Text("This week")).Class("this-week"),
        Link($"/?week={Plan.Monday.AddDays(7):yyyy-MM-dd}", Text("→")).Class("week-arrow").Attr("aria-label", "Next week"),
    ]).Class("week-nav");

    private static Widget Metric(string label, string value, string note, string kind) => Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 6, children: [
        Text(label).Class("metric-label"), Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [Text(value).Class("metric-value"), Text(note).Class("metric-note")]),
    ]).Class("metric " + kind);

    private static Widget Legend() => Row(mainAxisSize: MainAxisSize.Max, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 8, children: [
        Text("SHIFT COVERAGE").Class("legend-label"), Container(Text("Covered")).Class("legend-chip covered"), Container(Text("Short 1")).Class("legend-chip short"), Container(Text("Short 2+")).Class("legend-chip gap"),
        Expanded(SizedBox()), Text("Select any cell to adjust staffing").Class("legend-hint"),
    ]).Class("schedule-legend");

    private Widget Schedule()
    {
        var rows = new List<Widget?>();
        for (var site = 0; site < Sites.Length; site++)
        {
            rows.Add(Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 10, children: [
                Container(SizedBox()).Class("site-stripe site-" + site), Text(Sites[site]).Class("site-name"), Expanded(SizedBox()), Text($"0{site + 1}  /  SITE").Class("site-code"),
            ]).Class("site-band"));
            foreach (var role in Enumerable.Range(0, Roles.Length))
            {
                var cells = new List<Widget?> { Text(Roles[role]).Class("role-name") };
                for (var day = 0; day < 7; day++)
                {
                    var index = Array.FindIndex(Plan.Slots, x => x.Site == Sites[site] && x.Role == Roles[role] && x.Day == day);
                    var slot = index >= 0 ? Plan.Slots[index] : new Slot(Sites[site], Roles[role], day, 0, 0);
                    cells.Add(SlotCell(index, slot));
                }
                rows.Add(Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 5, children: cells).Class("schedule-row"));
            }
        }
        return Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 0, children: [
            Row(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 5, children: [Text("ROLE").Class("day-label role-head"), .. Enumerable.Range(0, 7).Select(day => Column(crossAxisAlignment: CrossAxisAlignment.Center, spacing: 2, children: [Text(Days[day]).Class("day-name"), Text(Plan.Monday.AddDays(day).ToString("dd")).Class("day-date")]).Class("day-head"))]).Class("day-header"),
            .. rows,
        ]).Class("schedule");
    }

    private Widget SlotCell(int index, Slot slot)
    {
        var delta = slot.Variance;
        var state = delta >= 0 ? "covered" : delta == -1 ? "short" : "gap";
        var key = "edit-" + index;
        return Column(crossAxisAlignment: CrossAxisAlignment.Center, mainAxisAlignment: MainAxisAlignment.Center, spacing: 2, children: [
            RawButton(Row(mainAxisSize: MainAxisSize.Min, crossAxisAlignment: CrossAxisAlignment.Center, spacing: 2, children: [Text(slot.Available.ToString()).Class("cell-available"), Text("/").Class("cell-slash"), Text(slot.Required.ToString()).Class("cell-required")]), command: Command.ShowModal(key)).Class("slot-button " + state).Attr("aria-label", $"{slot.Site}, {slot.Role}, {Days[slot.Day]}: {slot.Available} available of {slot.Required} required. Edit staffing"),
            Text(delta >= 0 ? "covered" : $"−{Math.Abs(delta)} open").Class("cell-status"),
            Editor(key, index, slot),
        ]).Class("slot-cell");
    }

    private Widget Editor(string key, int index, Slot slot) => RawDialog(key, Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 14, children: [
        Column(crossAxisAlignment: CrossAxisAlignment.Start, spacing: 4, children: [Text($"Edit {slot.Role} · {Days[slot.Day]}").Class("dialog-title"), Text($"{slot.Site}  /  {Plan.Monday.AddDays(slot.Day):MMMM d}").Class("dialog-context")]),
        Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 10, tag: SemanticTag.Form, children: [
            Text("Required staff"), Field("required", index, slot.Required.ToString(), true),
            Text("Available staff"), Field("available", index, slot.Available.ToString(), true),
            Field("site", index, slot.Site),
            Field("role", index, slot.Role),
            Field("day", index, slot.Day.ToString()),
            Field("revision", index, Plan.Revision.ToString()),
            Field("monday", index, Plan.Monday.ToString("yyyy-MM-dd")),
            Row(mainAxisAlignment: MainAxisAlignment.End, spacing: 8, children: [
                RawButton(Text("Cancel"), command: Command.Close(key)),
                RawButton(Text("Save changes"), submit: true).Class("ui-btn ui-accent")
            ]).Class("dialog-actions"),
        ]).Attr("method", "post").Attr("action", "/edit").Class("edit-form"),
        .. Plan.DonorsFor(slot).Select(source => TransferForm(slot, source)),
    ]).Class("editor-dialog"));

    private Widget TransferForm(Slot target, Slot source)
    {
        var id = 100 + Array.IndexOf(Plan.Slots, target) * Plan.Slots.Length + Array.IndexOf(Plan.Slots, source);
        return Column(crossAxisAlignment: CrossAxisAlignment.Stretch, spacing: 6, tag: SemanticTag.Form, children: [
            Field("monday", id, Plan.Monday.ToString("yyyy-MM-dd")),
            Field("revision", id, Plan.Revision.ToString()),
            Field("site", id, target.Site),
            Field("role", id, target.Role),
            Field("day", id, target.Day.ToString()),
            Field("source", id, source.Site),
            RawButton(Text($"Move 1 from {source.Site} ({source.Variance} spare)"), submit: true).Class("ui-btn"),
        ]).Attr("method", "post").Attr("action", "/transfer").Class("dialog-actions");
    }

    private static Widget Field(string name, int index, string value, bool visible = false) =>
        RawInput(new Signal<string>(name + index), name: name, type: visible ? InputType.Number : default,
            min: visible ? "0" : null, max: visible ? "999" : null, required: visible)
            .Attr("value", value).Attr("aria-label", name).Class(visible ? "edit-input" : "hidden-input");
}
