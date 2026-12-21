using RentCare.Domain.Common;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;
using RentCare.Domain.Workflow;

namespace RentCare.Tests.Domain;

public class MaintenanceWorkflowTests
{
    [Theory]
    [InlineData(RequestStatus.Submitted, RequestStatus.UnderReview)]
    [InlineData(RequestStatus.UnderReview, RequestStatus.Assigned)]
    [InlineData(RequestStatus.Assigned, RequestStatus.Accepted)]
    [InlineData(RequestStatus.Accepted, RequestStatus.InProgress)]
    [InlineData(RequestStatus.InProgress, RequestStatus.Completed)]
    [InlineData(RequestStatus.Completed, RequestStatus.Approved)]
    [InlineData(RequestStatus.Completed, RequestStatus.Reopened)]
    [InlineData(RequestStatus.Reopened, RequestStatus.Assigned)]
    [InlineData(RequestStatus.Submitted, RequestStatus.Rejected)]
    public void Allows_valid_transitions(RequestStatus from, RequestStatus to) =>
        Assert.True(MaintenanceWorkflow.CanTransition(from, to));

    [Theory]
    [InlineData(RequestStatus.Submitted, RequestStatus.Completed)]
    [InlineData(RequestStatus.Submitted, RequestStatus.Approved)]
    [InlineData(RequestStatus.Assigned, RequestStatus.Completed)]
    [InlineData(RequestStatus.InProgress, RequestStatus.Approved)]
    [InlineData(RequestStatus.Approved, RequestStatus.InProgress)]
    [InlineData(RequestStatus.Rejected, RequestStatus.Assigned)]
    public void Blocks_invalid_transitions(RequestStatus from, RequestStatus to)
    {
        Assert.False(MaintenanceWorkflow.CanTransition(from, to));
        Assert.Throws<DomainException>(() => MaintenanceWorkflow.EnsureCanTransition(from, to));
    }

    [Fact]
    public void ChangeStatus_records_history_and_resolution_time()
    {
        var r = new MaintenanceRequest();
        var actor = Guid.NewGuid();
        foreach (var s in MaintenanceWorkflow.HappyPath.Skip(1)) r.ChangeStatus(s, actor, s.ToString());

        Assert.Equal(RequestStatus.Approved, r.Status);
        Assert.Equal(6, r.StatusHistory.Count);
        Assert.NotNull(r.ResolvedAt);
        Assert.False(r.IsOpen);

        r.ChangeStatus(RequestStatus.Reopened, actor);
        Assert.Null(r.ResolvedAt);
        Assert.True(r.IsOpen);
    }

    [Theory]
    [InlineData(Priority.Emergency, 4)]
    [InlineData(Priority.High, 24)]
    [InlineData(Priority.Medium, 72)]
    [InlineData(Priority.Low, 168)]
    public void Response_targets_follow_priority(Priority p, int hours) =>
        Assert.Equal(hours, MaintenanceWorkflow.TargetResponseHours(p));

    [Fact]
    public void Worker_specialisation_matching()
    {
        var w = new Worker { Specialisations = [MaintenanceCategory.Plumbing] };
        Assert.True(w.CanHandle(MaintenanceCategory.Plumbing));
        Assert.False(w.CanHandle(MaintenanceCategory.Electrical));
    }
}
