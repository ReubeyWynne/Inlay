using System;
using System.Threading.Tasks;
using Bobcat;
using Wolverine.Bobcat;

namespace Scheduling;

[BobcatFeature("Assign work to an engineer")]
public class AssigningWork(SchedulingFixture app) : WolverineSpec(app.Host.Services), IClassFixture<SchedulingFixture>
{
    [Fact]
    public async Task an_assignment_records_the_engineer()
    {
        var job = Guid.NewGuid();
        await WhenReceived(new AllocateEngineer(job, "Ada"));
        await ThenDocument<Allocation>(job, new Allocation(job, "Ada"));
    }
}
