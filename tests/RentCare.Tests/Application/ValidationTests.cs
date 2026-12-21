using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Domain.Enums;

namespace RentCare.Tests.Application;

public class ValidationTests
{
    [Fact]
    public void Valid_maintenance_request_passes() => ModelValidator.EnsureValid(DemoHarness.LeakRequest());

    [Fact]
    public void Missing_title_category_and_short_description_fail()
    {
        var r = new CreateMaintenanceRequest { Title = "", Description = "short" };
        var ex = Assert.Throws<ValidationFailedException>(() => ModelValidator.EnsureValid(r));
        Assert.Contains(nameof(CreateMaintenanceRequest.Title), ex.Errors.Keys);
        Assert.Contains(nameof(CreateMaintenanceRequest.Description), ex.Errors.Keys);
        Assert.Contains(nameof(CreateMaintenanceRequest.Category), ex.Errors.Keys);
    }

    [Fact]
    public void Visit_date_in_the_past_fails()
    {
        var r = DemoHarness.LeakRequest();
        r.PreferredVisitDate = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
        var ex = Assert.Throws<ValidationFailedException>(() => ModelValidator.EnsureValid(r));
        Assert.Contains(nameof(CreateMaintenanceRequest.PreferredVisitDate), ex.Errors.Keys);
    }

    [Fact]
    public void Registration_requires_matching_passwords_terms_and_number()
    {
        var r = new RegisterRequest { FullName = "Test User", Email = "t@example.com", InviteCode = "WELCOME24", Password = "password", ConfirmPassword = "different", AcceptTerms = false };
        var ex = Assert.Throws<ValidationFailedException>(() => ModelValidator.EnsureValid(r));
        Assert.Contains(nameof(RegisterRequest.ConfirmPassword), ex.Errors.Keys);
        Assert.Contains(nameof(RegisterRequest.AcceptTerms), ex.Errors.Keys);
        Assert.Contains(nameof(RegisterRequest.Password), ex.Errors.Keys); // no digit
    }

    [Theory]
    [InlineData("HBR", true)]
    [InlineData("hb", false)]
    [InlineData("TOOLONG", false)]
    public void Property_code_format(string code, bool valid)
    {
        var r = new PropertyUpsertRequest { Name = "Test", Code = code, AddressLine = "1 Road", City = "Leeds", PostalCode = "LS1 1AA" };
        if (valid) ModelValidator.EnsureValid(r);
        else Assert.Throws<ValidationFailedException>(() => ModelValidator.EnsureValid(r));
    }

    [Fact]
    public void Worker_needs_a_specialisation()
    {
        var r = new WorkerUpsertRequest { FullName = "Ann Smith", Email = "ann@example.com", Phone = "+44 7700 900000" };
        Assert.Throws<ValidationFailedException>(() => ModelValidator.EnsureValid(r));
        r.Specialisations.Add(MaintenanceCategory.Plumbing);
        ModelValidator.EnsureValid(r);
    }

    [Fact]
    public void Labels_are_human_friendly()
    {
        Assert.Equal("Under review", Display.Label(RequestStatus.UnderReview));
        Assert.Equal("Air conditioning", Display.Label(MaintenanceCategory.AirConditioning));
        Assert.Equal("2 KB", Display.FileSize(2048));
    }
}
