namespace RentCare.Domain.Enums;

/// <summary>Application roles. Stored in the users table and mirrored into the Supabase JWT (app_metadata.role).</summary>
public enum UserRole
{
    Tenant = 0,
    Worker = 1,
    Manager = 2,
    Admin = 3
}

/// <summary>Lifecycle of a maintenance request. Transitions are enforced by <see cref="Workflow.MaintenanceWorkflow"/>.</summary>
public enum RequestStatus
{
    Submitted = 0,
    UnderReview = 1,
    Assigned = 2,
    Accepted = 3,
    InProgress = 4,
    Completed = 5,
    Approved = 6,
    Rejected = 7,
    Reopened = 8
}

public enum Priority
{
    Low = 0,
    Medium = 1,
    High = 2,
    Emergency = 3
}

public enum MaintenanceCategory
{
    Plumbing = 0,
    Electrical = 1,
    AirConditioning = 2,
    Heating = 3,
    Appliances = 4,
    StructuralDamage = 5,
    Cleaning = 6,
    PestControl = 7,
    Other = 8
}

public enum WorkOrderStatus
{
    Pending = 0,
    Accepted = 1,
    Declined = 2,
    InProgress = 3,
    Completed = 4,
    Closed = 5,
    Cancelled = 6
}

public enum UnitStatus
{
    Vacant = 0,
    Occupied = 1,
    UnderMaintenance = 2
}

public enum PropertyType
{
    ApartmentBuilding = 0,
    Townhouse = 1,
    MixedUse = 2,
    StudentHousing = 3
}

public enum WorkerAvailability
{
    Available = 0,
    Busy = 1,
    OffDuty = 2
}

public enum AttachmentKind
{
    IssuePhoto = 0,
    BeforePhoto = 1,
    AfterPhoto = 2,
    Document = 3
}

public enum WorkUpdateType
{
    StatusChange = 0,
    Note = 1,
    Photo = 2,
    Schedule = 3
}

public enum NotificationType
{
    RequestSubmitted = 0,
    WorkerAssigned = 1,
    StatusChanged = 2,
    RepairCompleted = 3,
    RequestApproved = 4,
    RequestReopened = 5,
    Announcement = 6,
    System = 7
}

public enum NoticeCategory
{
    General = 0,
    Maintenance = 1,
    Safety = 2,
    Event = 3
}

public enum DocumentCategory
{
    Lease = 0,
    Policy = 1,
    Manual = 2,
    Inspection = 3,
    Invoice = 4,
    Other = 5
}

public enum DocumentVisibility
{
    ManagersOnly = 0,
    Tenants = 1,
    Workers = 2,
    Everyone = 3
}
