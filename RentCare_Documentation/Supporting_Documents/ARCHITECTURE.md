# RentCare architecture

Diagrams (PNG + SVG, Mermaid sources in `RentCare_Documentation/Diagrams/Source`):
system architecture `Architecture/01`, Clean Architecture layers `Architecture/02`, deployment `Architecture/08`, ERD `Database/04`, workflow `Workflows/05`, navigation `Workflows/09`, use cases `UML/03`, sequences `UML/06`, `UML/07`.

## 1. Solution structure (actual)

| Project | Layer | Responsibility | References |
|---|---|---|---|
| `RentCare.Domain` | Domain | Entities (16), enums, `MaintenanceWorkflow` state machine, `DomainException` | — |
| `RentCare.Application` | Application | Service interfaces, platform abstractions (cache, offline, realtime, queue, storage, RAG), DTOs, request models with DataAnnotations, `ModelValidator`, display labels | Domain |
| `RentCare.Infrastructure` | Infrastructure (client-safe) | `Demo/*` services + seed data, `Http/*` API clients, `SignalRRealtimeClient`, `MemoryCacheService`, lexical RAG retriever + triage rules, `AddRentCareClient` composition | Application |
| `RentCare.Infrastructure.Server` | Infrastructure (server) | `RentCareDbContext` (EF Core/Npgsql), `SemanticKernelAIService`, background queue + hosted services, `SupabaseFileStorage`, email sender | Infrastructure |
| `RentCare.Infrastructure.Offline` | Infrastructure (device) | `SqliteOfflineStore` (cache + outbox), `OfflineSyncService` | Application |
| `RentCare.Shared` | Presentation | Razor Class Library: design system CSS, ~30 reusable components, **all mobile screens** (`Mobile/`) | Application |
| `RentCare.Web` | Presentation | Manager dashboard, Blazor WASM PWA (service worker, manifest) | Shared, Infrastructure |
| `RentCare.Mobile` | Presentation | .NET MAUI Blazor Hybrid host (SecureStorage, SQLite, BlazorWebView) | Shared, Infrastructure, Offline |
| `RentCare.Mobile.Preview` | Presentation | Browser host for the same mobile screens (demo/testing/screenshots) | Shared, Infrastructure |
| `RentCare.Api` | Presentation | Minimal API endpoints, JWT + policies, SignalR hub, problem details | Infrastructure.Server |
| `RentCare.Tests` | Tests | xUnit: domain, validation, workflow, SQLite, API integration | Api, Offline |

Why three infrastructure projects: the WebAssembly client must not ship EF Core, Npgsql or Semantic Kernel, and SQLite native libraries only make sense on devices. Splitting keeps the WASM download small and the dependency rule intact.

## 2. Dependency rule & SOLID

- Dependencies point inwards only: Presentation → Infrastructure → Application → Domain.
- **S**ingle responsibility: one service per aggregate; mapping in `DemoMapper`; validation in request models + `ModelValidator`.
- **O**pen/closed: new data sources are new implementations (Demo, Http, EF) — callers never change. `CachedPropertyService` is a decorator.
- **L**iskov: Demo and Http implementations satisfy the same contracts; the same pages run on both.
- **I**nterface segregation: auth, properties, units, tenants, workers, maintenance, work orders, notifications, notices, documents, dashboards, AI are separate interfaces.
- **D**ependency inversion: Razor components inject interfaces only; composition happens in `AddRentCareClient` / `Program.cs` / `MauiProgram.cs`.

## 3. Domain model & workflow

`MaintenanceRequest` is the aggregate root. Every status change goes through `ChangeStatus`, which calls `MaintenanceWorkflow.EnsureCanTransition` and appends a `RequestStatusHistory` row. Allowed transitions:

```
Submitted   → UnderReview | Assigned | Rejected
UnderReview → Assigned | Rejected
Assigned    → Accepted | UnderReview (declined) | Assigned (reassign)
Accepted    → InProgress | UnderReview (declined)
InProgress  → Completed            (requires ≥1 after photo — service rule)
Completed   → Approved | Reopened
Approved    → Reopened
Rejected    → Reopened
Reopened    → UnderReview | Assigned | Rejected
```
`WorkOrder` mirrors progress for the worker (`Pending → Accepted → InProgress → Completed → Closed`, or `Declined/Cancelled`). Response targets per priority (4/24/72/168 h) live in the domain and drive overdue flags and SLA reports.

## 4. Runtime modes

| Mode | Client services | Server | Use |
|---|---|---|---|
| **Demo** (default) | `Demo*` in-process with `DemoDataStore` | not needed | Demonstration, UI development, screenshots |
| **Api** | `Api*` over HTTP + SignalR client | `RentCare.Api` (today backed by the demo store) | Cross-app demo; production once the API uses Supabase |

Switch: `RentCare:DataMode` in `wwwroot/appsettings.json` (web, preview) or `MauiProgram.ClientOptions` (MAUI).

## 5. Cross-cutting concerns

| Concern | Implementation |
|---|---|
| Authentication | `IAuthService` (Demo / Api). API: JWT bearer (demo key or Supabase secret). Session persisted by `SessionPersistence` (sessionStorage / SecureStorage) |
| Authorisation | API policies `Staff`, `Worker`, `Tenant` + row-level checks in services + Supabase RLS |
| Validation | DataAnnotations on request models (forms) re-checked server-side (`ModelValidator.EnsureValid`) |
| Errors | `RentCareException` family → RFC 7807 → back to exceptions in `ApiClient` → `ErrorState` / toasts |
| Real-time | `IRealtimeNotifier` (server: SignalR hub context; demo: in-process bus) → `IRealtimeClient` (SignalR client / demo bus) |
| Background work | `IBackgroundTaskQueue` (bounded Channel) + `QueuedHostedService`; `MaintenanceReminderService` scans overdue requests every 30 min |
| Caching | `ICacheService` (`IMemoryCache`, prefix invalidation); `CachedPropertyService` decorator |
| Offline | `IOfflineStore` (SQLite), `ISyncService` (outbox replay + snapshot refresh) |
| AI / RAG | `IAIService` (retrieval-only or Semantic Kernel), `IKnowledgeRetriever` (lexical BM25 now, pgvector planned) |
| File storage | `IFileStorage` → `SupabaseFileStorage` (REST) |
| Audit | `AuditLog` rows written by services for every mutation |

## 6. UI architecture

- One stylesheet (`RentCare.Shared/wwwroot/css/rentcare.css`) with design tokens; palette: burgundy `#800021`, wine `#881144`, raspberry `#D1305F`, pink `#EC8499`, hot pink `#FF69B4`, blush `#F9DCDF`, navy ink `#243A66`.
- Reusable components (`RentCare.Shared/Components`): `Icon`, `Badge`, `StatusBadge`, `PriorityBadge`, `WorkOrderBadge`, `Avatar`, `Person`, `Card`, `KpiCard`, `PageHeader`, `Modal`, `ConfirmDialog`, `ToastHost`, `Loadable<T>` (loading/error/empty), `LoadingState`, `EmptyState`, `ErrorState`, `ProgressSteps`, `StatusTimeline`, `BarChart`, `DonutChart`, `ColumnChart`, `Meter`, `PhotoGrid` (lightbox), `PhotoPicker`, `SearchInput` (debounced), `Segmented`, `FormField`, `NotificationList`, `AssistantChat`, `DemoBanner`.
- Web: sidebar layout, top bar with search + notifications dropdown, responsive (sidebar collapses under 900 px).
- Mobile: app bar, bottom tab bar per role, sheets for dialogs, sticky action bar on job details, safe-area insets.
