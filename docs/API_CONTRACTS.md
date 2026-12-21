# RentCare API contracts

Implementation: `src/RentCare.Api/Endpoints/Endpoints.cs` · client: `src/RentCare.Infrastructure/Http/ApiServices.cs` · DTOs: `src/RentCare.Application/Contracts/`.
The examples below were **captured from the running API in demo mode** (ids shortened where marked).

## Conventions

| Item | Rule |
|---|---|
| Base path | `/api` (health at `/health`, OpenAPI at `/openapi/v1.json`, SignalR at `/hubs/maintenance`) |
| Format | JSON, `camelCase`, enums as strings (`"Plumbing"`, `"InProgress"`), dates ISO-8601, `DateOnly` as `"2026-12-23"` |
| Auth | `Authorization: Bearer <access token>`; demo tokens today, Supabase tokens later |
| Policies | **Staff** = Manager or Admin · **Worker** · **Tenant**. Row-level rules are enforced in services too |
| Paging | `page` (1-based), `pageSize` (max 200) → `{ items, totalCount, page, pageSize, totalPages, hasNext, hasPrevious }` |
| Errors | RFC 7807 `application/problem+json`: `{ type, title, detail, status, code, errors? }` |

Status codes: `200` OK · `201` created · `204` no content · `400` bad request · `401` not signed in / bad credentials · `403` wrong role · `404` not found (also used when a worker requests another worker's job) · `409` workflow rule violated (`invalid_transition`, `worker_unavailable`, `property_in_use`…) · `422` validation (`errors` per field) · `503` network (client-side only).

Validation error example (real):
```json
{
  "type": "https://rentcare.dev/errors/validation_failed",
  "title": "Title must be 5–90 characters. Please add a bit more detail (at least 15 characters). Choose a category.",
  "status": 422,
  "code": "validation_failed",
  "errors": {
    "Title": ["Title must be 5–90 characters."],
    "Description": ["Please add a bit more detail (at least 15 characters)."],
    "Category": ["Choose a category."]
  }
}
```

---

## Authentication

| Method & path | Auth | Body → Response |
|---|---|---|
| `POST /api/auth/login` | — | `LoginRequest{email,password,rememberMe}` → `AuthSession` |
| `POST /api/auth/register` | — | `RegisterRequest{fullName,email,phone,inviteCode,password,confirmPassword,acceptTerms}` → `AuthSession` |
| `POST /api/auth/forgot-password` | — | `{email}` → `202` |
| `POST /api/auth/refresh` | — | `{refreshToken}` → `AuthSession` |
| `POST /api/auth/logout` | any | → `204` |
| `GET /api/auth/me` · `PUT /api/auth/me` | any | → `UserDto` · `UpdateProfileRequest{fullName,phone}` → `UserDto` |
| `GET /api/auth/demo-accounts` | — | demo only: `[{label,email,role}]`, `[]` otherwise |

`POST /api/auth/login`
```json
{ "email": "emma.clarke@rentcare.demo", "password": "Demo@123" }
```
`200`
```json
{
  "user": { "id": "ed4d3302-be42-39b4-…", "email": "emma.clarke@rentcare.demo", "fullName": "Emma Clarke",
            "phone": "+44 7700 900412", "role": "Tenant", "initials": "EC", "firstName": "Emma" },
  "accessToken": "eyJhbGciOiJIUzI1NiIsInR5…",
  "refreshToken": "…",
  "expiresAt": "2026-12-21T14:39:03.321615+00:00",
  "isDemo": true
}
```
`401` → `code: "invalid_credentials"`.

## Properties & units

| Method & path | Policy | Notes |
|---|---|---|
| `GET /api/properties?search=` | any | `PropertyDto[]` (`totalUnits, occupiedUnits, openRequests, managerName`) |
| `GET /api/properties/{id}` | any | `PropertyDto` |
| `POST /api/properties` | Staff | `PropertyUpsertRequest{name,code(^[A-Z]{2,5}$),addressLine,city,postalCode,type,yearBuilt,description}` → `201` |
| `PUT /api/properties/{id}` | Staff | same body → `PropertyDto` |
| `DELETE /api/properties/{id}` | Staff | `204`; `409 property_in_use` if occupied units exist |
| `GET /api/properties/{id}/units` | any | `UnitDto[]` |
| `GET /api/units?status=Vacant` | Staff | `UnitDto[]` |
| `GET /api/units/{id}` · `POST /api/units` · `PUT /api/units/{id}` | Staff | `UnitUpsertRequest{propertyId,unitNumber,floor,bedrooms,bathrooms,areaSqm,monthlyRent,status}` |
| `GET /api/units/{id}/tenancies` | Staff | `TenancyHistoryDto[]` |

```json
POST /api/properties
{ "name": "Riverside Mews", "code": "RVM", "addressLine": "2 Mill Lane", "city": "York",
  "postalCode": "YO1 7HH", "type": "Townhouse", "yearBuilt": 2009, "description": "Six mews houses." }
```

## Tenants

| Method & path | Policy | Notes |
|---|---|---|
| `GET /api/tenants?search=&propertyId=` | Staff | `TenantDto[]` |
| `GET /api/tenants/{id}` | Staff or self | `TenantDto` |
| `POST /api/tenants` · `PUT /api/tenants/{id}` | Staff | `TenantUpsertRequest{fullName,email,phone,unitId,leaseStart,leaseEnd,monthlyRent,emergencyContactName,emergencyContactPhone}` |
| `POST /api/tenants/{id}/end-tenancy` | Staff | `{ "endDate": "2026-12-31" }` → `204` |
| `GET /api/tenants/me/home` | Tenant | `MyHomeDto{tenant,property,unit,managerName,managerEmail,managerPhone,officeHours,emergencyLine}` |

## Workers

| Method & path | Policy | Notes |
|---|---|---|
| `GET /api/workers?search=&specialisation=` | Staff | `WorkerDto[]` |
| `GET /api/workers/suggestions?category=Plumbing` | Staff | ranked by skill match, availability, utilisation, rating |
| `GET /api/workers/me` | Worker | own `WorkerDto` |
| `GET /api/workers/{id}` | Staff or self | |
| `POST /api/workers` · `PUT /api/workers/{id}` | Staff | `WorkerUpsertRequest{fullName,email,phone,companyName,specialisations[],availability,hourlyRate,maxConcurrentJobs}` |
| `PUT /api/workers/{id}/availability` | Staff or self | `{ "availability": "Busy" }` → `204` |
| `GET /api/workers/{id}/jobs?includeClosed=true` | Staff or self | `WorkOrderDto[]` |

`WorkerDto` (real):
```json
{ "id": "229c6e51-…", "userId": "1a3b1538-…", "fullName": "James Carter", "email": "james.carter@rentcare.demo",
  "phone": "+44 7700 900801", "companyName": "Carter & Sons Plumbing", "specialisations": ["Plumbing", "Heating"],
  "availability": "Available", "hourlyRate": 42, "rating": 4.9, "activeJobs": 4, "completedJobs": 6,
  "maxConcurrentJobs": 5, "utilisation": 0.8, "initials": "JC" }
```

## Maintenance requests

| Method & path | Policy | Body / notes |
|---|---|---|
| `GET /api/maintenance` | any (scoped) | query: `search,status,priority,category,propertyId,workerId,tenantId,openOnly,sortBy(newest\|oldest\|priority\|updated),page,pageSize` → `PagedResult<MaintenanceRequestSummaryDto>` |
| `GET /api/maintenance/{id}` | any (scoped) | `MaintenanceRequestDetailDto` |
| `POST /api/maintenance` | Tenant | `CreateMaintenanceRequest` → `201` |
| `PUT /api/maintenance/{id}` / `PUT …/priority` | Staff | `{ "priority": "Emergency" }` |
| `POST /api/maintenance/{id}/review` | Staff | Submitted/Reopened → UnderReview |
| `POST /api/maintenance/{id}/assign` | Staff | `AssignWorkerRequest{workerId,scheduledFor,estimatedHours,instructions}` → Assigned (creates work order) |
| `POST /api/maintenance/{id}/approve` | Staff | `{ "note": null }` Completed → Approved |
| `POST /api/maintenance/{id}/reject` | Staff | `{ "reason": "…" }` (≥5 chars) |
| `POST /api/maintenance/{id}/reopen` | Staff | `{ "reason": "…" }` |
| `POST /api/maintenance/{id}/notes` | any (scoped) | `{ "body": "…", "isInternal": true }` (internal only honoured for staff) |
| `POST /api/maintenance/{id}/photos` | any (scoped) | `UploadFile[]` `{fileName, contentType, content(base64)}` |
| `POST /api/maintenance/{id}/cancel` | Tenant | withdraw while Submitted/UnderReview |
| `POST /api/maintenance/{id}/complete` | Worker | alias of work-order completion |

Visibility: managers see all; tenants only their own; workers only requests they have a work order for. Internal notes and tenant phone/email are removed for tenants.

`POST /api/maintenance` (tenant)
```json
{
  "title": "Leaking pipe under bathroom sink",
  "description": "Water is dripping from the pipe joint under the basin.",
  "category": "Plumbing",
  "priority": "High",
  "preferredVisitDate": "2026-12-23",
  "preferredTimeWindow": "Morning (8:00–12:00)",
  "accessInstructions": "Key with concierge",
  "permissionToEnter": true,
  "photos": [ { "fileName": "leak.jpg", "contentType": "image/jpeg", "content": "/9j/4AAQSkZJRgABAQ…" } ]
}
```
`201` (real, trimmed):
```json
{
  "summary": {
    "id": "263558f4-0c17-4c47-859d-0977369937f9", "referenceNumber": "RC-1041",
    "title": "Leaking pipe under bathroom sink", "category": "Plumbing", "priority": "High", "status": "Submitted",
    "propertyName": "Harbour View Residences", "unitNumber": "4B", "tenantName": "Emma Clarke",
    "createdAt": "2026-12-21T12:39:03.50+00:00", "photoCount": 0, "isOpen": true
  },
  "description": "Water is dripping from the pipe joint under the basin.",
  "attachments": [],
  "timeline": [ { "status": "Submitted", "title": "Request submitted", "note": "Request submitted from the RentCare app.",
                  "actorName": "Emma Clarke", "occurredAt": "2026-12-21T12:39:03.50+00:00" } ],
  "notes": [],
  "allowedNextStatuses": ["UnderReview", "Assigned", "Rejected"]
}
```
`POST /api/maintenance/{id}/assign`
```json
{ "workerId": "229c6e51-…", "scheduledFor": "2026-12-22T10:00:00+00:00", "estimatedHours": 1.5,
  "instructions": "Check the compression fitting; key with concierge." }
```
Errors: `409 invalid_transition` ("A request cannot move from Submitted to Approved."), `409 worker_unavailable` (off duty).

## Work orders (workers)

| Method & path | Policy | Notes |
|---|---|---|
| `GET /api/work-orders/mine?includeClosed=false` | Worker | only the caller's jobs |
| `GET /api/work-orders?status=` | Staff | all work orders |
| `GET /api/work-orders/schedule?from=2026-12-21&to=2026-12-27&workerId=` | Staff (any worker) / Worker (own) | `ScheduleItemDto[]` |
| `GET /api/work-orders/{id}` | Staff or assigned worker | `404` for other workers |
| `POST …/{id}/accept` | Worker | Pending → Accepted (request → Accepted) |
| `POST …/{id}/decline` | Worker | `{reason}` → request back to UnderReview |
| `POST …/{id}/start` | Worker | Accepted → InProgress |
| `POST …/{id}/schedule` | Worker/Staff | `ScheduleVisitRequest{date:"2026-12-22", time:"10:30", note}` |
| `POST …/{id}/updates` | Worker | `{ "message": "Replaced washer" }` |
| `POST …/{id}/photos?kind=BeforePhoto\|AfterPhoto` | Worker | `UploadFile[]` |
| `POST …/{id}/complete` | Worker | `CompleteWorkRequest{summary,actualHours}`; `422 after_photo_required` without an after photo |

## Notifications, announcements, documents

| Method & path | Policy |
|---|---|
| `GET /api/notifications?unreadOnly=false` → `NotificationDto[]` | any (own) |
| `GET /api/notifications/unread-count` → `{ "count": 5 }` | any |
| `PUT /api/notifications/{id}/read` · `PUT /api/notifications/read-all` → `204` | any |
| `GET /api/notices?propertyId=` | Staff |
| `GET /api/notices/mine` | any (tenant: own property + global, not expired) |
| `POST /api/notices` · `PUT /api/notices/{id}` · `DELETE /api/notices/{id}` | Staff — `NoticeUpsertRequest{propertyId,title,body,category,isPinned,expiresAt}`; creating notifies affected tenants |
| `GET /api/documents?search=&category=&propertyId=` | any (filtered by visibility) |
| `POST /api/documents` | Staff — `DocumentUploadRequest{title,category,visibility,propertyId,isKnowledgeSource,file}` (≤25 MB) |
| `PUT /api/documents/{id}/knowledge-source` `{ "isKnowledgeSource": true }` · `DELETE /api/documents/{id}` | Staff |

## Dashboards, reports, AI

| Method & path | Policy | Response |
|---|---|---|
| `GET /api/dashboard/manager` | Staff | `ManagerDashboardDto` (KPIs, recent requests, activity, status/category breakdowns, worker load) |
| `GET /api/dashboard/tenant` | Tenant | `TenantDashboardDto` |
| `GET /api/dashboard/worker` | Worker | `WorkerDashboardDto` |
| `GET /api/reports?from=2026-07-01&to=2026-12-21&propertyId=` | Staff | `ReportDto` (per month, category, priority, property, SLA, reopen rate, worker performance) |
| `GET /api/ai/mode` | any | `{ "mode": "Demo retrieval · no LLM connected" }` |
| `POST /api/ai/ask` | any | `AiChatRequest{question,history[]}` → `AiAnswerDto{answer,sources[{documentId,title,snippet,score}],mode,followUps[]}` |
| `POST /api/ai/triage` | any | `{title,description}` → `TriageSuggestionDto{category,priority,confidence,reason,safetyAdvice}` |
| `GET /api/ai/requests/{id}/summary` | Staff | `{ "summary": "…" }` |

## Real-time (SignalR) — `/hubs/maintenance`

Connect with `?access_token=<jwt>`. Server → client methods: `RequestCreated`, `WorkerAssigned`, `WorkOrderStatusChanged`, `RepairCompleted`, `NotificationCreated`. Payloads are the records in `RentCare.Application/Interfaces/IPlatform.cs` (see handoff §G).
