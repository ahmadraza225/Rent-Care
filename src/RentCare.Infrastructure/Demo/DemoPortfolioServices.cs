using RentCare.Application.Common;
using RentCare.Application.Contracts;
using RentCare.Application.Interfaces;
using RentCare.Domain.Entities;
using RentCare.Domain.Enums;

namespace RentCare.Infrastructure.Demo;

/// <summary>
/// Demo authentication. Accepts the seeded demo accounts (password <see cref="DemoDataStore.DemoPassword"/>)
/// and accounts created through the demo registration screen. Issues an opaque fake token — NOT a real JWT.
/// Replace with ApiAuthService (Supabase GoTrue via RentCare.Api) for production.
/// </summary>
public sealed class DemoAuthService(DemoDataStore store, DemoOptions options) : IAuthService
{
    public AuthSession? Session { get; private set; }
    public UserDto? CurrentUser => Session?.User;
    public bool IsAuthenticated => Session is not null;
    public event Action? AuthStateChanged;

    public IReadOnlyList<(string Label, string Email, UserRole Role)> DemoAccounts { get; } =
    [
        ("Property manager", DemoDataStore.ManagerEmail, UserRole.Manager),
        ("Tenant", DemoDataStore.TenantEmail, UserRole.Tenant),
        ("Maintenance worker", DemoDataStore.WorkerEmail, UserRole.Worker),
    ];

    private Task Delay(CancellationToken ct) => options.LatencyMs > 0 ? Task.Delay(options.LatencyMs * 2, ct) : Task.CompletedTask;

    public async Task<AuthSession> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        await Delay(ct);
        User user;
        lock (store.Sync)
        {
            user = store.ValidateCredentials(request.Email, request.Password)
                   ?? throw new RentCareException("The email or password is incorrect.", "invalid_credentials", 401);
            user.LastLoginAt = DateTimeOffset.UtcNow;
            store.Audit(user.Id, "auth.login", nameof(User), user.Id);
        }
        return SetSession(user.ToDto());
    }

    public async Task<AuthSession> RegisterAsync(RegisterRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        await Delay(ct);
        User user;
        lock (store.Sync)
        {
            if (store.Users.Any(u => string.Equals(u.Email, request.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
                throw new RentCareException("An account with this email already exists.", "email_taken", 409);
            var code = request.InviteCode?.Trim();
            (UserRole Role, Guid? UnitId) invite = (request.Role, request.UnitId);
            if (!string.IsNullOrEmpty(code) && !store.InviteCodes.TryGetValue(code, out invite))
                throw Invalid(nameof(request.InviteCode), "This invitation code is not valid or has already been used.");
            if (string.IsNullOrEmpty(code) && request.Role is not (UserRole.Tenant or UserRole.Worker))
                throw Invalid(nameof(request.InviteCode), "Manager accounts need an invitation code from an existing manager.");
            if (invite.Role == UserRole.Tenant && (invite.UnitId is not { } home || store.Units.All(u => u.Id != home) || store.ActiveTenancyForUnit(home) is not null))
                throw Invalid(string.IsNullOrEmpty(code) ? nameof(request.UnitId) : nameof(request.InviteCode), "This home is no longer available. Choose another one.");

            user = new User { Email = request.Email.Trim(), FullName = request.FullName.Trim(), Phone = request.Phone, Role = invite.Role };
            store.Users.Add(user);
            store.RegisteredPasswords[user.Email] = request.Password;

            if (invite.Role == UserRole.Tenant && invite.UnitId is { } unitId)
            {
                var unit = store.Units.First(u => u.Id == unitId);
                var tenant = new Tenant { UserId = user.Id, User = user };
                var tenancy = new Tenancy
                {
                    TenantId = tenant.Id, UnitId = unit.Id, StartDate = DateOnly.FromDateTime(DateTime.Today),
                    EndDate = DateOnly.FromDateTime(DateTime.Today).AddYears(1), MonthlyRent = unit.MonthlyRent, Deposit = unit.MonthlyRent
                };
                tenant.Tenancies.Add(tenancy);
                store.Tenants.Add(tenant);
                store.Tenancies.Add(tenancy);
                unit.Status = UnitStatus.Occupied;
            }
            else if (invite.Role == UserRole.Worker)
            {
                store.Workers.Add(new Worker { UserId = user.Id, User = user, CompanyName = string.IsNullOrWhiteSpace(request.CompanyName) ? null : request.CompanyName.Trim(),
                    Specialisations = request.Specialisations.Count > 0 ? request.Specialisations.Distinct().ToList() : [MaintenanceCategory.Other] });
            }
            store.Audit(user.Id, "auth.register", nameof(User), user.Id, $"invite={request.InviteCode}");
        }
        return SetSession(user.ToDto());
    }

    private static ValidationFailedException Invalid(string field, string message) => new(new Dictionary<string, string[]> { [field] = [message] });

    public Task<IReadOnlyList<AvailableHomeDto>> GetAvailableHomesAsync(CancellationToken ct = default)
    {
        lock (store.Sync) return Task.FromResult(store.AvailableHomes());
    }

    public async Task SendPasswordResetAsync(ForgotPasswordRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        await Delay(ct);
        // Demo mode: no email is sent. The real implementation calls Supabase /auth/v1/recover via the API.
    }

    public Task ResetPasswordAsync(ResetPasswordRequest request, CancellationToken ct = default) =>
        throw new RentCareException("Password reset is not available in demo mode.", "demo_mode", 409);

    public Task<AuthSession> RefreshAsync(CancellationToken ct = default) =>
        Session is null ? throw new UnauthenticatedException() : Task.FromResult(SetSession(Session.User));

    public async Task<UserDto> UpdateProfileAsync(UpdateProfileRequest request, CancellationToken ct = default)
    {
        ModelValidator.EnsureValid(request);
        if (Session is null) throw new UnauthenticatedException();
        await Delay(ct);
        UserDto dto;
        lock (store.Sync)
        {
            var user = store.UserById(Session.User.Id);
            user.FullName = request.FullName.Trim();
            user.Phone = request.Phone;
            user.Touch();
            dto = user.ToDto();
        }
        SetSession(dto);
        return dto;
    }

    public Task<bool> RestoreAsync(AuthSession session, CancellationToken ct = default)
    {
        // Demo data is re-seeded on every start; seeded accounts keep deterministic ids, registered ones do not survive.
        UserDto? user;
        lock (store.Sync) user = store.Users.FirstOrDefault(u => u.Id == session.User.Id && u.IsActive)?.ToDto();
        if (user is null || session.ExpiresAt < DateTimeOffset.UtcNow) return Task.FromResult(false);
        Session = session with { User = user };
        AuthStateChanged?.Invoke();
        return Task.FromResult(true);
    }

    public Task LogoutAsync(CancellationToken ct = default)
    {
        Session = null;
        AuthStateChanged?.Invoke();
        return Task.CompletedTask;
    }

    private AuthSession SetSession(UserDto user)
    {
        Session = new AuthSession(user, $"demo-{Guid.NewGuid():N}", $"demo-refresh-{Guid.NewGuid():N}", DateTimeOffset.UtcNow.AddHours(8), IsDemo: true);
        AuthStateChanged?.Invoke();
        return Session;
    }
}

/// <summary>Client-side current user: whoever is signed in through IAuthService.</summary>
public sealed class AuthCurrentUserContext(IAuthService auth) : ICurrentUserContext
{
    public UserDto? User => auth.CurrentUser;
}

public sealed class DemoPropertyService(DemoDataStore store, ICurrentUserContext current, DemoOptions options, ICacheService cache)
    : DemoServiceBase(store, current, options), IPropertyService
{
    public async Task<IReadOnlyList<PropertyDto>> GetAllAsync(string? search = null, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => Store.Properties
            .Where(p => string.IsNullOrWhiteSpace(search) || p.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                        || p.City.Contains(search, StringComparison.OrdinalIgnoreCase) || p.Code.Contains(search, StringComparison.OrdinalIgnoreCase))
            .OrderBy(p => p.Name).Select(p => p.ToDto(Store)).ToList());
    }

    public async Task<PropertyDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => (Store.Properties.FirstOrDefault(p => p.Id == id) ?? throw new NotFoundException("Property", id)).ToDto(Store));
    }

    public async Task<PropertyDto> CreateAsync(PropertyUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            if (Store.Properties.Any(p => p.Code == request.Code))
                throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(request.Code)] = ["This code is already used by another property."] });
            var p = new Property { ManagerUserId = Me.Id };
            Apply(p, request);
            Store.Properties.Add(p);
            Store.Audit(Me.Id, "property.create", nameof(Property), p.Id, p.Name);
            return p.ToDto(Store);
        });
        cache.RemoveByPrefix(CacheKeys.Properties);
        return dto;
    }

    public async Task<PropertyDto> UpdateAsync(Guid id, PropertyUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            var p = Store.Properties.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Property", id);
            if (Store.Properties.Any(x => x.Code == request.Code && x.Id != id))
                throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(request.Code)] = ["This code is already used by another property."] });
            Apply(p, request);
            p.Touch();
            Store.Audit(Me.Id, "property.update", nameof(Property), p.Id, p.Name);
            return p.ToDto(Store);
        });
        cache.RemoveByPrefix(CacheKeys.Properties);
        return dto;
    }

    public async Task DeleteAsync(Guid id, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        Locked(() =>
        {
            var p = Store.Properties.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Property", id);
            if (Store.Units.Any(u => u.PropertyId == id && u.Status == UnitStatus.Occupied))
                throw new RentCareException("This property still has occupied units. End the tenancies first.", "property_in_use", 409);
            Store.Units.RemoveAll(u => u.PropertyId == id);
            Store.Properties.Remove(p);
            Store.Audit(Me.Id, "property.delete", nameof(Property), id, p.Name);
        });
        cache.RemoveByPrefix(CacheKeys.Properties);
    }

    private static void Apply(Property p, PropertyUpsertRequest r)
    {
        p.Name = r.Name.Trim(); p.Code = r.Code.Trim().ToUpperInvariant(); p.AddressLine = r.AddressLine.Trim(); p.City = r.City.Trim();
        p.PostalCode = r.PostalCode.Trim().ToUpperInvariant(); p.Type = r.Type; p.YearBuilt = r.YearBuilt; p.Description = r.Description;
    }
}

public sealed class DemoUnitService(DemoDataStore store, ICurrentUserContext current, DemoOptions options, ICacheService cache)
    : DemoServiceBase(store, current, options), IUnitService
{
    public async Task<IReadOnlyList<UnitDto>> GetByPropertyAsync(Guid propertyId, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => Store.Units.Where(u => u.PropertyId == propertyId)
            .OrderBy(u => u.Floor).ThenBy(u => u.UnitNumber.Length).ThenBy(u => u.UnitNumber).Select(u => u.ToDto(Store)).ToList());
    }

    public async Task<IReadOnlyList<UnitDto>> GetAllAsync(UnitStatus? status = null, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => Store.Units.Where(u => status is null || u.Status == status)
            .Select(u => u.ToDto(Store)).OrderBy(u => u.PropertyName).ThenBy(u => u.UnitNumber).ToList());
    }

    public async Task<UnitDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => (Store.Units.FirstOrDefault(u => u.Id == id) ?? throw new NotFoundException("Unit", id)).ToDto(Store));
    }

    public async Task<UnitDto> CreateAsync(UnitUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            var property = Store.Properties.FirstOrDefault(p => p.Id == request.PropertyId) ?? throw new NotFoundException("Property", request.PropertyId);
            if (Store.Units.Any(u => u.PropertyId == property.Id && string.Equals(u.UnitNumber, request.UnitNumber.Trim(), StringComparison.OrdinalIgnoreCase)))
                throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(request.UnitNumber)] = ["This unit number already exists in the property."] });
            var unit = new Unit { PropertyId = property.Id, Property = property };
            Apply(unit, request);
            Store.Units.Add(unit);
            property.Units.Add(unit);
            Store.Audit(Me.Id, "unit.create", nameof(Unit), unit.Id, unit.UnitNumber);
            return unit.ToDto(Store);
        });
        cache.RemoveByPrefix(CacheKeys.Units);
        cache.RemoveByPrefix(CacheKeys.Properties);
        return dto;
    }

    public async Task<UnitDto> UpdateAsync(Guid id, UnitUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        var dto = Locked(() =>
        {
            var unit = Store.Units.FirstOrDefault(u => u.Id == id) ?? throw new NotFoundException("Unit", id);
            if (request.Status == UnitStatus.Vacant && Store.ActiveTenancyForUnit(id) is not null)
                throw new RentCareException("This unit has an active tenancy. End the tenancy before marking it vacant.", "unit_occupied", 409);
            Apply(unit, request);
            unit.Touch();
            Store.Audit(Me.Id, "unit.update", nameof(Unit), unit.Id, unit.UnitNumber);
            return unit.ToDto(Store);
        });
        cache.RemoveByPrefix(CacheKeys.Units);
        cache.RemoveByPrefix(CacheKeys.Properties);
        return dto;
    }

    public async Task<IReadOnlyList<TenancyHistoryDto>> GetTenancyHistoryAsync(Guid unitId, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var unit = Store.Units.FirstOrDefault(u => u.Id == unitId) ?? throw new NotFoundException("Unit", unitId);
            return Store.Tenancies.Where(t => t.UnitId == unitId).OrderByDescending(t => t.StartDate)
                .Select(t => new TenancyHistoryDto(t.Id, Store.UserById(Store.Tenants.First(x => x.Id == t.TenantId).UserId).FullName, unit.UnitNumber, t.StartDate, t.EndDate, t.MonthlyRent))
                .ToList();
        });
    }

    private static void Apply(Unit u, UnitUpsertRequest r)
    {
        u.UnitNumber = r.UnitNumber.Trim(); u.Floor = r.Floor; u.Bedrooms = r.Bedrooms; u.Bathrooms = r.Bathrooms;
        u.AreaSqm = r.AreaSqm; u.MonthlyRent = r.MonthlyRent; u.Status = r.Status;
    }
}

public sealed class DemoTenantService(DemoDataStore store, ICurrentUserContext current, DemoOptions options)
    : DemoServiceBase(store, current, options), ITenantService
{
    public async Task<IReadOnlyList<TenantDto>> GetAllAsync(string? search = null, Guid? propertyId = null, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        return Locked(() => Store.Tenants.Select(t => t.ToDto(Store))
            .Where(t => t.HasActiveTenancy || propertyId is null)
            .Where(t => propertyId is null || t.PropertyId == propertyId)
            .Where(t => string.IsNullOrWhiteSpace(search) || t.FullName.Contains(search, StringComparison.OrdinalIgnoreCase)
                        || t.Email.Contains(search, StringComparison.OrdinalIgnoreCase) || (t.UnitNumber?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(t => t.FullName).ToList());
    }

    public async Task<TenantDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var t = Store.Tenants.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Tenant", id);
            if (!IsStaff && t.UserId != Me.Id) throw new ForbiddenException();
            return t.ToDto(Store);
        });
    }

    public async Task<TenantDto> CreateAsync(TenantUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            if (Store.Users.Any(u => string.Equals(u.Email, request.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
                throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(request.Email)] = ["A user with this email already exists."] });
            var user = new User { Email = request.Email.Trim(), FullName = request.FullName.Trim(), Phone = request.Phone, Role = UserRole.Tenant };
            var tenant = new Tenant { UserId = user.Id, User = user, EmergencyContactName = request.EmergencyContactName, EmergencyContactPhone = request.EmergencyContactPhone };
            Store.Users.Add(user);
            Store.Tenants.Add(tenant);
            if (request.UnitId is { } unitId) StartTenancy(tenant, unitId, request);
            Store.Audit(Me.Id, "tenant.create", nameof(Tenant), tenant.Id, user.FullName);
            return tenant.ToDto(Store);
        });
    }

    public async Task<TenantDto> UpdateAsync(Guid id, TenantUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var tenant = Store.Tenants.FirstOrDefault(t => t.Id == id) ?? throw new NotFoundException("Tenant", id);
            var user = Store.UserById(tenant.UserId);
            user.FullName = request.FullName.Trim(); user.Email = request.Email.Trim(); user.Phone = request.Phone;
            tenant.EmergencyContactName = request.EmergencyContactName; tenant.EmergencyContactPhone = request.EmergencyContactPhone;
            var active = Store.ActiveTenancy(tenant.Id);
            if (request.UnitId is { } unitId && active?.UnitId != unitId)
            {
                if (active is not null) EndTenancy(active, DateOnly.FromDateTime(DateTime.Today));
                StartTenancy(tenant, unitId, request);
            }
            else if (active is not null)
            {
                if (request.LeaseStart is { } s) active.StartDate = s;
                active.EndDate = request.LeaseEnd;
                if (request.MonthlyRent is { } rent) active.MonthlyRent = rent;
            }
            tenant.Touch();
            Store.Audit(Me.Id, "tenant.update", nameof(Tenant), tenant.Id, user.FullName);
            return tenant.ToDto(Store);
        });
    }

    public async Task EndTenancyAsync(Guid tenantId, DateOnly endDate, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        Locked(() =>
        {
            var active = Store.ActiveTenancy(tenantId) ?? throw new RentCareException("This tenant has no active tenancy.", "no_tenancy", 409);
            EndTenancy(active, endDate);
            Store.Audit(Me.Id, "tenancy.end", nameof(Tenancy), active.Id);
        });
    }

    public async Task<MyHomeDto> GetMyHomeAsync(CancellationToken ct = default)
    {
        RequireRole(UserRole.Tenant);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var tenant = Store.TenantByUser(Me.Id) ?? throw new NotFoundException("Tenant profile", Me.Id);
            var tenancy = Store.ActiveTenancy(tenant.Id) ?? throw new RentCareException("You don't have an active tenancy yet. Contact your property manager.", "no_tenancy", 404);
            var unit = Store.Units.First(u => u.Id == tenancy.UnitId);
            var property = Store.Properties.First(p => p.Id == unit.PropertyId);
            var manager = property.ManagerUserId is { } m ? Store.UserById(m) : Store.Users.First(u => u.Role == UserRole.Manager);
            return new MyHomeDto(tenant.ToDto(Store), property.ToDto(Store), unit.ToDto(Store), manager.FullName, manager.Email, manager.Phone ?? "",
                "Mon–Fri, 8:30–17:30", "+44 161 555 0199");
        });
    }

    private void StartTenancy(Tenant tenant, Guid unitId, TenantUpsertRequest r)
    {
        var unit = Store.Units.FirstOrDefault(u => u.Id == unitId) ?? throw new NotFoundException("Unit", unitId);
        if (Store.ActiveTenancyForUnit(unitId) is not null)
            throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(r.UnitId)] = ["This unit already has an active tenant."] });
        var start = r.LeaseStart ?? DateOnly.FromDateTime(DateTime.Today);
        var tenancy = new Tenancy
        {
            TenantId = tenant.Id, UnitId = unitId, StartDate = start, EndDate = r.LeaseEnd ?? start.AddYears(1).AddDays(-1),
            MonthlyRent = r.MonthlyRent ?? unit.MonthlyRent, Deposit = Math.Round((r.MonthlyRent ?? unit.MonthlyRent) * 1.15m)
        };
        Store.Tenancies.Add(tenancy);
        tenant.Tenancies.Add(tenancy);
        unit.Status = UnitStatus.Occupied;
    }

    private void EndTenancy(Tenancy tenancy, DateOnly endDate)
    {
        tenancy.EndDate = endDate < DateOnly.FromDateTime(DateTime.Today) ? endDate : DateOnly.FromDateTime(DateTime.Today).AddDays(-1);
        var unit = Store.Units.First(u => u.Id == tenancy.UnitId);
        unit.Status = UnitStatus.Vacant;
    }
}

public sealed class DemoWorkerService(DemoDataStore store, ICurrentUserContext current, DemoOptions options)
    : DemoServiceBase(store, current, options), IWorkerService
{
    public async Task<IReadOnlyList<WorkerDto>> GetAllAsync(string? search = null, MaintenanceCategory? specialisation = null, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        return Locked(() => Store.Workers.Select(w => w.ToDto(Store))
            .Where(w => specialisation is null || w.Specialisations.Contains(specialisation.Value))
            .Where(w => string.IsNullOrWhiteSpace(search) || w.FullName.Contains(search, StringComparison.OrdinalIgnoreCase)
                        || (w.CompanyName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .OrderBy(w => w.FullName).ToList());
    }

    public async Task<WorkerDto> GetByIdAsync(Guid id, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var w = Store.Workers.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Worker", id);
            if (!IsStaff && w.UserId != Me.Id) throw new ForbiddenException();
            return w.ToDto(Store);
        });
    }

    public async Task<WorkerDto> GetMyProfileAsync(CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() => (Store.WorkerByUser(Me.Id) ?? throw new NotFoundException("Worker profile", Me.Id)).ToDto(Store));
    }

    public async Task<WorkerDto> CreateAsync(WorkerUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            if (Store.Users.Any(u => string.Equals(u.Email, request.Email.Trim(), StringComparison.OrdinalIgnoreCase)))
                throw new ValidationFailedException(new Dictionary<string, string[]> { [nameof(request.Email)] = ["A user with this email already exists."] });
            var user = new User { Email = request.Email.Trim(), FullName = request.FullName.Trim(), Phone = request.Phone, Role = UserRole.Worker };
            var w = new Worker { UserId = user.Id, User = user };
            Apply(w, request);
            Store.Users.Add(user);
            Store.Workers.Add(w);
            Store.Audit(Me.Id, "worker.create", nameof(Worker), w.Id, user.FullName);
            return w.ToDto(Store);
        });
    }

    public async Task<WorkerDto> UpdateAsync(Guid id, WorkerUpsertRequest request, CancellationToken ct = default)
    {
        RequireStaff();
        ModelValidator.EnsureValid(request);
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var w = Store.Workers.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Worker", id);
            var user = Store.UserById(w.UserId);
            user.FullName = request.FullName.Trim(); user.Email = request.Email.Trim(); user.Phone = request.Phone;
            Apply(w, request);
            w.Touch();
            Store.Audit(Me.Id, "worker.update", nameof(Worker), w.Id, user.FullName);
            return w.ToDto(Store);
        });
    }

    public async Task SetAvailabilityAsync(Guid id, WorkerAvailability availability, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        Locked(() =>
        {
            var w = Store.Workers.FirstOrDefault(x => x.Id == id) ?? throw new NotFoundException("Worker", id);
            if (!IsStaff && w.UserId != Me.Id) throw new ForbiddenException();
            w.Availability = availability;
            w.Touch();
        });
    }

    public async Task<IReadOnlyList<WorkOrderDto>> GetJobsAsync(Guid workerId, bool includeClosed = true, CancellationToken ct = default)
    {
        await LatencyAsync(ct);
        return Locked(() =>
        {
            var w = Store.Workers.FirstOrDefault(x => x.Id == workerId) ?? throw new NotFoundException("Worker", workerId);
            if (!IsStaff && w.UserId != Me.Id) throw new ForbiddenException();
            return Store.WorkOrders.Where(o => o.WorkerId == workerId && (includeClosed || o.IsActive))
                .OrderByDescending(o => o.CreatedAt).Select(o => o.ToDto(Store)).ToList();
        });
    }

    public async Task<IReadOnlyList<WorkerDto>> SuggestForCategoryAsync(MaintenanceCategory category, CancellationToken ct = default)
    {
        RequireStaff();
        await LatencyAsync(ct);
        return Locked(() => Store.Workers.Select(w => (Worker: w, Dto: w.ToDto(Store)))
            .OrderByDescending(x => x.Worker.Specialisations.Contains(category))
            .ThenBy(x => x.Worker.Availability)
            .ThenBy(x => x.Dto.Utilisation)
            .ThenByDescending(x => x.Worker.Rating)
            .Select(x => x.Dto).ToList());
    }

    private static void Apply(Worker w, WorkerUpsertRequest r)
    {
        w.CompanyName = r.CompanyName; w.Specialisations = r.Specialisations.Distinct().ToList(); w.Availability = r.Availability;
        w.HourlyRate = r.HourlyRate; w.MaxConcurrentJobs = r.MaxConcurrentJobs;
    }
}
