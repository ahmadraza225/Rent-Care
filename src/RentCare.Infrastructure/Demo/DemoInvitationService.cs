using System.Security.Cryptography;
using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Demo;

public sealed class DemoInvitationService(DemoDataStore store, ICurrentUserContext me) : IInvitationService
{
    public Task<IReadOnlyList<InvitationDto>> GetAllAsync(CancellationToken ct = default)
    {
        RequireStaff();
        lock (store.Sync)
            return Task.FromResult<IReadOnlyList<InvitationDto>>(store.InviteCodes.Select(i => ToDto(i.Key, i.Value.Role, i.Value.UnitId)).OrderBy(i => i.Role).ThenBy(i => i.Code).ToList());
    }

    public Task<InvitationDto> CreateAsync(CreateInvitationRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        lock (store.Sync)
        {
            var unitId = request.Role == UserRole.Tenant ? request.UnitId : null;
            if (request.Role == UserRole.Admin) throw new ForbiddenException("Administrator accounts cannot be created by invitation.");
            if (request.Role == UserRole.Tenant && (unitId is not { } id || store.AvailableHomes().All(h => h.UnitId != id)))
                throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(request.UnitId)] = ["Choose a vacant home for the tenant."] });
            var code = RandomNumberGenerator.GetString("ABCDEFGHJKLMNPQRSTUVWXYZ23456789", 8);
            store.InviteCodes[code] = (request.Role, unitId);
            store.Audit(me.User!.Id, "invitation.create", "InviteCode", null, request.Role.ToString());
            return Task.FromResult(ToDto(code, request.Role, unitId));
        }
    }

    public Task RevokeAsync(string code, CancellationToken ct = default)
    {
        RequireStaff();
        lock (store.Sync)
            if (!store.InviteCodes.Remove(code)) throw new RentCareException("This invitation no longer exists.", "not_found", 404);
        return Task.CompletedTask;
    }

    private InvitationDto ToDto(string code, UserRole role, Guid? unitId)
    {
        var unit = store.Units.FirstOrDefault(u => u.Id == unitId);
        var property = store.Properties.FirstOrDefault(p => p.Id == unit?.PropertyId);
        return new InvitationDto(code, role, unit is null ? null : $"{property?.Name}, unit {unit.UnitNumber}");
    }

    private void RequireStaff()
    {
        if (me.User?.Role is not (UserRole.Manager or UserRole.Admin)) throw new ForbiddenException("Only managers can manage invitations.");
    }
}
