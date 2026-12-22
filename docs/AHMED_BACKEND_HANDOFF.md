# RentCare — Backend Handoff for Ahmed

> **Audience:** Ahmed, who will connect Supabase and finish the backend.
> **Short version:** the whole UI, the business workflow, the API surface, the HTTP clients, SignalR, offline storage and the AI pipeline all exist and are tested against an **in-memory demo data store**. Your job is to replace that demo store with **Supabase (PostgreSQL + Auth + Storage)** behind the *same interfaces*, without touching any Razor page.

Everything in this document is accurate as of the handoff commit. Where something is **not** done, it says so.

> **Update (22 December 2026):** Supabase is now connected. This document describes the state before that work; [DEPLOYMENT.md](DEPLOYMENT.md) describes the current setup.

---

## A. Project overview

**RentCare — Smart Property Maintenance & Tenant Management System.** Tenants report repairs (with photos) and follow progress; property managers triage, assign, schedule and approve; maintenance workers accept jobs, post updates, upload before/after photos and complete work.

| Component | Project | Tech | Users |
|---|---|---|---|
| Mobile app | `src/RentCare.Mobile` | .NET MAUI Blazor Hybrid (net10.0-windows; Android/iOS opt-in) | Tenants, workers |
| Mobile preview | `src/RentCare.Mobile.Preview` | Blazor WebAssembly host for the same mobile screens | Demos, screenshots, browser testing |
| Web dashboard | `src/RentCare.Web` | Blazor WebAssembly PWA | Property managers / admins |
| API | `src/RentCare.Api` | ASP.NET Core 10 minimal APIs, JWT, SignalR | All clients |
| Shared UI | `src/RentCare.Shared` | Razor Class Library (design system + all mobile screens) | — |

**Stack:** C# 13 / .NET 10 · Blazor WASM · MAUI Blazor Hybrid · ASP.NET Core · EF Core 10 (+ Npgsql) · Supabase PostgreSQL · SQLite (Microsoft.Data.Sqlite) · SignalR · Microsoft Semantic Kernel 1.83 · RAG (lexical retriever now, pgvector planned) · Docker · xUnit.

**Current status in one table**

| Area | Status |
|---|---|
| All screens (21 web routes, 21 mobile routes, plus dialogs) | ✅ Implemented and working in demo mode |
| Maintenance workflow (9 statuses, state machine) | ✅ Implemented in Domain, enforced by services, 57 xUnit tests pass |
| API endpoints (≈80) | ✅ Implemented, run against demo data, integration-tested |
| HTTP client services (`DataMode=Api`) | ✅ Implemented for every interface; exercised manually and through API tests |
| JWT auth + role policies | ✅ Works with **demo-issued** JWTs. ⚠️ Supabase JWT validation is coded but **untested** |
| Supabase database | ❌ **Not connected.** SQL schema + EF model are ready; data services for Postgres are **not written** |
| Supabase Storage | ⚠️ `SupabaseFileStorage` written against the REST API, **untested**, not wired into uploads yet |
| SignalR | ✅ Hub + server notifier + client implemented. In demo mode an in-process bus is used instead |
| SQLite offline | ✅ Store + outbox + sync service implemented and tested; registered in MAUI only |
| Semantic Kernel RAG | ⚠️ Service written; **no API key was available**, so only the retrieval-only fallback has run |
| Email / push | ❌ `LoggingEmailSender` only logs. No push provider |

---

## B. Architecture

```
RentCare/
├─ src/
│  ├─ RentCare.Domain                 entities, enums, MaintenanceWorkflow (no dependencies)
│  ├─ RentCare.Application            interfaces (IAuthService, IPropertyService …), DTOs, request models + validation
│  ├─ RentCare.Infrastructure         client-safe: Demo/*, Http/* (API clients), Realtime (SignalR client), Caching, AI retrieval
│  ├─ RentCare.Infrastructure.Server  server-only: EF Core DbContext, Semantic Kernel, background jobs, Supabase storage
│  ├─ RentCare.Infrastructure.Offline SQLite offline store + sync (MAUI)
│  ├─ RentCare.Shared                 Razor class library: design system, components, mobile screens (Mobile/*)
│  ├─ RentCare.Web                    manager dashboard (Blazor WASM PWA)
│  ├─ RentCare.Mobile                 MAUI Blazor Hybrid host
│  ├─ RentCare.Mobile.Preview         WASM host for mobile screens
│  └─ RentCare.Api                    ASP.NET Core API (Endpoints/, Auth/, Realtime/)
├─ tests/RentCare.Tests               xUnit (domain, validation, demo workflow, SQLite, API integration)
├─ database/schema.sql                Supabase schema, indexes, RLS, storage buckets
├─ docker/                            Dockerfiles + nginx
└─ docs/                              this file and the other guides
```

**Dependency rule:** Domain ← Application ← Infrastructure* ← Presentation. Razor components only ever inject **Application interfaces**. There is no mock data inside any `.razor` file.

**Data flow (today vs. target)**

```
Today (demo):   Razor page → IMaintenanceRequestService → DemoMaintenanceRequestService → DemoDataStore (memory)

Api mode:       Razor page → IMaintenanceRequestService → ApiMaintenanceRequestService → HTTP → RentCare.Api
                RentCare.Api → IMaintenanceRequestService → DemoMaintenanceRequestService → DemoDataStore   (current)
Target:         RentCare.Api → IMaintenanceRequestService → EfMaintenanceRequestService → RentCareDbContext → Supabase  ← YOU
```

So the clients are already finished for production: you set `RentCare:DataMode = "Api"` on the clients, and implement the server-side services.

The **single switch** for clients is `RentCare.Infrastructure/DependencyInjection.cs → AddRentCareClient()`. The **single switch** for the server is `RentCare.Api/Program.cs` (`RentCare:DataMode`, currently only `Demo` is implemented and anything else throws a clear startup error pointing here).

---

## C. Supabase setup

1. **Create the project** at supabase.com → New project. Pick the closest region, save the DB password in a password manager.
2. **Run the schema:** SQL Editor → paste `database/schema.sql` → Run. It creates 17 tables, indexes, RLS helper functions, policies, a signup trigger, storage buckets and a pgvector similarity function. *(The script was written carefully but has not been executed against a live project — fix anything the editor reports.)*
3. **Auth:** Authentication → Providers → enable Email. Turn on "Confirm email" for production. Set Site URL / redirect URLs to the web app origin (for password reset links).
4. **Roles:** the app role lives in `public.users.role` (`Tenant|Worker|Manager|Admin`). New sign-ups become `Tenant` through the `on_auth_user_created` trigger. Promote staff manually:
   ```sql
   update public.users set role = 'Manager' where email = 'manager@yourdomain.com';
   ```
   Recommended: also copy the role into the JWT (Authentication → Hooks → *Custom access token hook*) as a top-level `role`-like claim, e.g. `app_role`, so the API can authorise without a DB hit. Then change `RentCareClaims.Role` in `src/RentCare.Api/Auth/ApiAuth.cs` to that claim name. ⚠️ Supabase already uses the `role` claim for `authenticated`; do not overwrite it.
5. **Storage buckets** (created by the script, all private): `maintenance-photos` (10 MB, images), `documents` (25 MB), `avatars` (2 MB). Path convention: `requests/{requestId}/{fileId}.jpg`, `workorders/{workOrderId}/…`, `documents/{documentId}.pdf`.
6. **Environment variables** — copy `.env.example` to `.env` (never commit):

| Variable | Where to find it | Used by |
|---|---|---|
| `Supabase__Url` | Project Settings → API | API |
| `Supabase__AnonKey` | Project Settings → API | (optional) clients using Supabase JS directly |
| `Supabase__ServiceRoleKey` | Project Settings → API (secret) | API only — bypasses RLS |
| `Supabase__JwtSecret` | Project Settings → API → JWT secret | API token validation |
| `ConnectionStrings__Supabase` | Project Settings → Database → Connection pooler (port 6543, transaction mode) | EF Core |
| `AI__Provider`, `AI__Model`, `AI__ApiKey`, `AI__Endpoint` | OpenAI / Azure | Semantic Kernel |
| `RentCare__DataMode` | `Demo` today → your new mode | API |

**Connection configuration (to add in `Program.cs`):**
```csharp
builder.Services.AddDbContext<RentCareDbContext>(o =>
    o.UseNpgsql(config.GetConnectionString("Supabase"), npg => npg.EnableRetryOnFailure()));
```
Use the **pooler** connection string with `Max Auto Prepare=0` or `No Reset On Close=true` if you use transaction mode (PgBouncer does not support prepared statements across transactions).

**RLS strategy:** the API connects as the service role (bypasses RLS) and enforces rules in the services — the same rules the demo services enforce today. RLS exists so that any direct client access (Supabase JS, Realtime, Storage signed uploads) is still safe. Keep both.

---

## D. Database schema

Full DDL: `database/schema.sql`. Field-level reference: `docs/DATABASE_SCHEMA.md`. EF model with identical names: `src/RentCare.Infrastructure.Server/Persistence/RentCareDbContext.cs`.

Key decisions:
- All ids are `uuid`; `users.id` = `auth.users.id`.
- Enums are stored as **text** with `CHECK` constraints using the exact C# names (`EF HasConversion<string>()`).
- `maintenance_requests.reference_number` defaults to `'RC-' || nextval('request_reference_seq')` starting at 1001.
- `tenancies` keeps history; "active" = `end_date is null or end_date >= current_date`.
- `work_orders`: many per request over time; a partial unique index guarantees only one *active* (`Pending|Accepted|InProgress`).
- `request_status_history` is the audit trail of the workflow and drives every timeline in the UI.
- `document_chunks.embedding vector(1536)` + `match_document_chunks()` for RAG.

Relationships: property 1–* units · unit 1–* tenancies · tenant 1–* tenancies · tenant 1–* requests · request 1–* attachments / history / notes / work orders · worker 1–* work orders · work order 1–* work updates · user 1–* notifications. ERD: `RentCare_Documentation/Diagrams/Database/04-erd.png`.

**Migrations:** either run `schema.sql`, or generate EF migrations from the existing model:
```bash
dotnet tool install -g dotnet-ef
dotnet ef migrations add InitialCreate -p src/RentCare.Infrastructure.Server -s src/RentCare.Api
```
(The API references `Microsoft.EntityFrameworkCore.Design`; you will need `AddDbContext` registered first. Prefer the SQL script for RLS/storage, which EF does not create.)

---

## E. API integration

Base URL: `https://<api-host>/`. JSON, camelCase, enums as strings (`RentCareJson.Options`). Errors are RFC 7807 problem details with `code` and, for 422, `errors{field:[messages]}`. Full list with request/response examples: **`docs/API_CONTRACTS.md`**. OpenAPI document at `/openapi/v1.json` when the API runs.

Summary (all under `/api`, all require a bearer token except login/register/forgot-password/refresh/demo-accounts):

| Area | Endpoints |
|---|---|
| Auth | `POST auth/login` · `POST auth/register` · `POST auth/forgot-password` · `POST auth/refresh` · `POST auth/logout` · `GET/PUT auth/me` · `GET auth/demo-accounts` |
| Properties | `GET/POST properties` · `GET/PUT/DELETE properties/{id}` · `GET properties/{id}/units` |
| Units | `GET/POST units` · `GET/PUT units/{id}` · `GET units/{id}/tenancies` |
| Tenants | `GET/POST tenants` · `GET/PUT tenants/{id}` · `POST tenants/{id}/end-tenancy` · `GET tenants/me/home` |
| Workers | `GET/POST workers` · `GET workers/me` · `GET workers/suggestions?category=` · `GET/PUT workers/{id}` · `PUT workers/{id}/availability` · `GET workers/{id}/jobs` |
| Maintenance | `GET/POST maintenance` · `GET/PUT maintenance/{id}` · `PUT …/priority` · `POST …/review` · `…/assign` · `…/approve` · `…/reject` · `…/reopen` · `…/notes` · `…/photos` · `…/cancel` · `…/complete` |
| Work orders | `GET work-orders` · `GET work-orders/mine` · `GET work-orders/schedule` · `GET work-orders/{id}` · `POST …/accept` · `…/decline` · `…/start` · `…/schedule` · `…/updates` · `…/photos?kind=` · `…/complete` |
| Notifications | `GET notifications` · `GET notifications/unread-count` · `PUT notifications/{id}/read` · `PUT notifications/read-all` |
| Announcements | `GET/POST notices` · `GET notices/mine` · `PUT/DELETE notices/{id}` |
| Documents | `GET/POST documents` · `PUT documents/{id}/knowledge-source` · `DELETE documents/{id}` |
| Dashboards | `GET dashboard/manager` · `GET dashboard/tenant` · `GET dashboard/worker` · `GET reports?from&to&propertyId` |
| AI | `GET ai/mode` · `POST ai/ask` · `POST ai/triage` · `GET ai/requests/{id}/summary` |

Authorisation: policies `Staff` (Manager/Admin), `Worker`, `Tenant` on the endpoint groups **plus** row-level checks in the services (a worker only ever sees work orders assigned to them; a tenant only their requests; internal notes never reach tenants).

**Auth endpoints in Supabase mode — what to change.** `POST /api/auth/login` currently validates against the demo store and issues a demo JWT. Replace with a call to Supabase GoTrue:
```http
POST {SUPABASE_URL}/auth/v1/token?grant_type=password
apikey: {ANON_KEY}
{ "email": "...", "password": "..." }
```
Map the result to `AuthSession(user, access_token, refresh_token, expires_at, IsDemo:false)` where `user` comes from `public.users`. Likewise `register` → `/auth/v1/signup` (then validate the invite code and create `tenants`/`tenancies` rows), `refresh` → `/auth/v1/token?grant_type=refresh_token`, `forgot-password` → `/auth/v1/recover`. JWT validation for Supabase tokens is already in `Program.cs` (`Supabase:JwtSecret`, issuer `{url}/auth/v1`, audience `authenticated`). Note: newer Supabase projects may use asymmetric signing keys (JWKS) — if so, switch to `options.Authority = "{url}/auth/v1"` + JWKS instead of the shared secret.

---

## F. Frontend integration

**Which services use demo data:** every implementation in `src/RentCare.Infrastructure/Demo/` — `DemoAuthService`, `DemoPropertyService`, `DemoUnitService`, `DemoTenantService`, `DemoWorkerService`, `DemoMaintenanceRequestService`, `DemoWorkOrderService`, `DemoNotificationService`, `DemoNoticeService`, `DemoDocumentService`, `DemoDashboardService`, plus `RetrievalOnlyAIService` for AI. Seed data: `DemoDataStore.cs` (4 properties, 72 units, ~65 tenants, 8 workers, 40 requests, notices, documents).

**Interfaces needing real implementations (server side):** `IPropertyService, IUnitService, ITenantService, IWorkerService, IMaintenanceRequestService, IWorkOrderService, INotificationService, INoticeService, IDocumentService, IDashboardService` (+ Supabase-backed auth endpoints). The demo implementations are the **reference implementation of the business rules** — port the logic, swap `Store.Requests` for `db.MaintenanceRequests`. `DemoMapper.cs` shows exactly how every DTO is built.

**Where services are injected:**
- Clients: `AddRentCareClient(options)` in `RentCare.Web/Program.cs`, `RentCare.Mobile/MauiProgram.cs`, `RentCare.Mobile.Preview/Program.cs`.
- Server: `RentCare.Api/Program.cs` → `AddDemoApplicationServices(scoped: true)`.

**How to switch clients to the real API:** `RentCare.Web/wwwroot/appsettings.json`
```json
{ "RentCare": { "DataMode": "Api", "ApiBaseUrl": "https://your-api.example.com/" } }
```
MAUI: `MauiProgram.ClientOptions` (`DataMode = DataMode.Api`, Android emulator → `http://10.0.2.2:5180/`). Add the web origin to `Cors:Origins` on the API. You can try this **today** against the demo API: run the API (`dotnet run --project src/RentCare.Api`), set the web app to `Api` mode → tenant, manager and worker now share one dataset across apps.

**Auth state:** `IAuthService.Session / CurrentUser / AuthStateChanged`. `SessionPersistence` (Shared) saves the session to `sessionStorage` (web) or MAUI `SecureStorage` and restores it at startup (`IAuthService.RestoreAsync`). `ApiClient` attaches `Authorization: Bearer`, refreshes once on 401, then logs out.

**Role-based navigation:** web `MainLayout.razor` redirects to `/login` when signed out and blocks non-staff with a message. Mobile `MobileLayout.razor` picks the tenant or worker tab bar from `CurrentUser.Role`; `MobileStart.razor` (`/`) routes by role; managers are told to use the web dashboard.

**API errors:** throw/return problem details; `ApiClient` converts them to `RentCareException` / `ValidationFailedException` / `ForbiddenException` / `UnauthenticatedException`. Pages show them through `ErrorState`, inline alerts or `ToastService.Error(ex)` via `ErrorText.From(ex)`. Network failures become code `network_error` (used by the offline queue).

**Photo uploads:** `PhotoPicker.razor` reads files (camera/gallery on mobile) into `UploadFile(fileName, contentType, bytes)` with type/size checks (JPEG/PNG/WebP/HEIC, ≤10 MB, ≤6). Today they are sent as base64 inside JSON. For production do **one** of:
1. Keep the endpoint, and in the server service upload bytes to Supabase Storage with `IFileStorage.UploadAsync(StorageBuckets.MaintenancePhotos, $"requests/{id}/{fileId}.jpg", …)`, store `storage_path`, and return signed URLs (`GetSignedUrlAsync`, e.g. 1 h) in `AttachmentDto.Url`; **or**
2. (Better for large files) add `POST /api/maintenance/{id}/upload-url` that returns a Supabase signed upload URL; the client PUTs the file directly, then calls `POST …/photos` with metadata only.

---

## G. SignalR integration

Hub: `RentCare.Api/Realtime/MaintenanceHub.cs` at **`/hubs/maintenance`**, `[Authorize]`, token via `?access_token=` (handled in `Program.cs`). On connect the connection joins `user:{userId}` and `role:{Role}`.

Contract (`RealtimeContract` in `Application/Interfaces/IPlatform.cs`):

| Method | Payload | Sent to |
|---|---|---|
| `RequestCreated` | `{ requestId, referenceNumber, title, priority, propertyId, occurredAt }` | `role:Manager`, `role:Admin` |
| `WorkerAssigned` | `{ requestId, workOrderId, workerId, workerUserId, referenceNumber, scheduledFor, occurredAt }` | `user:{worker}`, `role:Manager` |
| `WorkOrderStatusChanged` | `{ requestId, workOrderId, status, referenceNumber, occurredAt }` | tenant user, managers, worker |
| `RepairCompleted` | `{ requestId, workOrderId, referenceNumber, occurredAt }` | `role:Manager` |
| `NotificationCreated` | `{ userId, notification: NotificationDto, occurredAt }` | `user:{userId}` |

Server side you only call `IRealtimeNotifier.PublishAsync(evt, groups)` after a successful `SaveChanges` — `SignalRRealtimeNotifier` is already registered. Client side `SignalRRealtimeClient` is registered automatically in Api mode; pages and layouts already react (toasts, badge counts, auto-refresh of the open request). Scale-out: add `AddStackExchangeRedis()` or Azure SignalR when running more than one API instance.

---

## H. SQLite offline storage & sync

Implemented in `src/RentCare.Infrastructure.Offline` and registered in `MauiProgram.cs` (file `FileSystem.AppDataDirectory/rentcare-offline.db`).
- `cache_items(collection, item_key, json, updated_at)` — collections: `current_user`, `my_home`, `maintenance_requests`, `worker_jobs`, `notices`, `properties`.
- `pending_ops(id, operation_type, entity_type, entity_id, payload_json, created_at, attempts, last_error, completed_at)` — the outbox.
- `OfflineSyncService.SyncAsync()`: push outbox in order → refresh caches for the user's role. Runs when the mobile layout loads and from Profile → *Sync now*. Worker notes typed while offline are queued (`IOfflineNoteQueue`) and replayed.
- Conflict policy: server wins for reads; queued writes are append-only (notes/comments).

**Remaining for you / next iteration:** read-through fallback (show cached `worker_jobs` when `network_error` occurs — the data is cached, but pages currently show the error state rather than the cache), connectivity detection via `Connectivity.Current.NetworkAccess` to trigger sync automatically, and queuing photo uploads offline (store bytes on disk, path in payload).

---

## I. Semantic Kernel & RAG

- `RentCare.Infrastructure.Server/AI/SemanticKernelAIService.cs`: builds a grounded prompt from the top-k chunks for the caller's role, calls `IChatCompletionService`, cites sources, falls back to the retrieval-only answer on provider errors. Enabled automatically in `Program.cs` when `AI:Provider` (`OpenAI`/`AzureOpenAI`) and `AI:ApiKey` are set. **Never tested with a real key.**
- `IKnowledgeRetriever`: today `LexicalKnowledgeRetriever` (BM25 over paragraphs of `documents.extracted_text` where `is_knowledge_source = true`, filtered by visibility).
- **Approved sources:** managers tick *Approve as AI knowledge source* on the Documents page (`PUT /api/documents/{id}/knowledge-source`).

To finish RAG:
1. On document upload (or when approved) → extract text (PdfPig for PDF, OpenXML for DOCX) into `documents.extracted_text`; queue it with `IBackgroundTaskQueue`.
2. Chunk (~800 tokens, 100 overlap), embed with SK `ITextEmbeddingGenerationService` (`text-embedding-3-small`, 1536 dims), insert into `document_chunks`.
3. Implement `PgVectorKnowledgeRetriever : IKnowledgeRetriever` that embeds the question and calls `select * from match_document_chunks(@embedding, @k, @audience)`.
4. Register it instead of the lexical one. Remove chunks when a document is un-approved or deleted.

---

## J. Docker & testing

- `docker/Dockerfile.api` (multi-stage, port 8080, `/health` healthcheck), `docker/Dockerfile.web` (publish WASM → nginx with SPA fallback), `docker-compose.yml` (api + web, optional `db` profile with local Postgres that runs `schema.sql`).
  ```bash
  cp .env.example .env
  docker compose up --build           # web http://localhost:8081, api http://localhost:8080/health
  ```
  ⚠️ The Docker daemon was not running on the build machine, so **the images have not been built yet**. The files follow the standard .NET 10 patterns; expect at most small path fixes.
- Tests: `dotnet test` → **57 passing** (domain state machine, validation, full three-role workflow on demo services, RLS-equivalent visibility rules, triage/retrieval, cache, SQLite store/outbox, API integration with `WebApplicationFactory`).
- When you add EF services, add integration tests with **Testcontainers.PostgreSql** running `schema.sql`, and reuse the workflow test in `tests/RentCare.Tests/Infrastructure/DemoWorkflowTests.cs` against the EF implementation — the assertions should hold unchanged.

---

## K. Ahmed's implementation checklist

1. ☐ Create Supabase project; run `database/schema.sql`; fix any SQL errors; create the first Manager user.
2. ☐ Fill `.env` / user-secrets for the API (never commit them).
3. ☐ Register `RentCareDbContext` with Npgsql in `Program.cs`; verify with a smoke query (`/health` can report DB connectivity).
4. ☐ Replace demo auth endpoints with Supabase GoTrue calls (login/register/refresh/forgot); load the profile from `public.users`; add the custom access-token hook for the app role.
5. ☐ Implement `HttpCurrentUserContext` for Supabase mode (load `public.users` by `sub`; cache per request).
6. ☐ Implement EF services (`RentCare.Infrastructure.Server/Persistence/Services/Ef*Service.cs`) for all ten interfaces by porting the demo services; add `RentCare:DataMode = "Supabase"` branch in `Program.cs`.
7. ☐ Write workflow changes in a transaction: request status + history + work order + notifications, then `PublishAsync` realtime events after commit.
8. ☐ Wire `SupabaseFileStorage` into photo/document uploads; return signed URLs in DTOs.
9. ☐ Implement `IEmailSender` (SMTP/Resend/SendGrid) and queue emails from notifications.
10. ☐ Enable Semantic Kernel (`AI__*`), implement text extraction + embeddings + `PgVectorKnowledgeRetriever`.
11. ☐ Switch web + mobile to `DataMode=Api`, set `ApiBaseUrl`, CORS origins.
12. ☐ Build and run the Docker images; deploy API + web; add HTTPS.
13. ☐ Add Testcontainers integration tests; keep `dotnet test` green.
14. ☐ Remove or hide demo accounts (`GET /api/auth/demo-accounts` returns `[]` when the demo store is not registered).

---

## L. Known limitations (honest list)

- **No real persistence.** Demo data lives in memory per process and resets on restart. Web, mobile preview and API each have their own copy unless clients use `DataMode=Api`.
- **Demo auth is not secure**: fixed demo password, demo tokens. It exists only for demonstration.
- Photos in demo mode are stored as base64 data URLs in memory; seeded photos are clearly labelled generated illustrations ("DEMO IMAGE"), not real photographs.
- Documents in demo mode keep metadata only; "Open document" explains that storage is not connected.
- Notification preferences are session-only (no `user_settings` table yet). Push notifications are not implemented.
- The AI assistant in demo mode does **not** use an LLM — it returns extracts from approved documents with citations (the UI says so).
- MAUI was built and run for **Windows** only. Android/iOS need the `maui` workload + SDKs (`-p:RentCareAllPlatforms=true`); not built here.
- Docker images and `schema.sql` have not been executed on this machine (no daemon / no Supabase project).
- Offline mode caches data and queues notes; pages do not yet fall back to cached data automatically when offline.
