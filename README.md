# RentCare — Smart Property Maintenance & Tenant Management System

RentCare connects **tenants**, **property managers** and **maintenance workers** in a single repair workflow: a tenant reports a leaking pipe with photos, the manager triages and assigns a plumber, the plumber accepts, works and uploads before/after photos, and the manager approves before the tenant is notified that the repair is closed.

| | |
|---|---|
| **Web dashboard** (managers) | Blazor WebAssembly PWA — `src/RentCare.Web` |
| **Mobile app** (tenants & workers) | .NET MAUI Blazor Hybrid — `src/RentCare.Mobile` (+ browser preview `src/RentCare.Mobile.Preview`) |
| **API** | ASP.NET Core 10, JWT, SignalR — `src/RentCare.Api` |
| **Architecture** | Clean Architecture: Domain → Application → Infrastructure → Presentation |
| **Data** | Supabase PostgreSQL, Auth and Storage when deployed (`RentCare__DataMode=Supabase`); in-memory **demo data** for local development |

> **Deployment:** Supabase + Render, see **[docs/DEPLOYMENT.md](docs/DEPLOYMENT.md)**. Without configuration, every app still runs locally on fictional in-memory demo data.

## Quick start

```powershell
dotnet workload install maui-windows                                    # once, for the MAUI app
dotnet build RentCare.sln
dotnet test                                                             # 72 tests
dotnet run --project src/RentCare.Web --launch-profile http             # http://localhost:5200
dotnet run --project src/RentCare.Mobile.Preview --launch-profile http  # http://localhost:5210
dotnet run --project src/RentCare.Mobile -f net10.0-windows10.0.19041.0 # native MAUI window
dotnet run --project src/RentCare.Api --launch-profile http             # http://localhost:5180/health
```

Demo accounts — password **`111111`**

| Role | Email | App |
|---|---|---|
| Property manager | `ahmedraza225@gmail.com` | Web dashboard |
| Property manager | `sarah.mitchell@rentcare.demo` | Web dashboard |
| Tenant | `usman@gmail.com` | Mobile |
| Tenant | `emma.clarke@rentcare.demo` | Mobile |
| Maintenance worker | `james.carter@rentcare.demo` | Mobile |

New accounts: `/register`. Tenants choose a vacant home, workers their trades, managers need an invitation code (Settings → Invitations).

## What's inside

- **Manager web dashboard:** KPI overview, maintenance queue with search/filters/sorting/CSV, request details with progress timeline, worker assignment (ranked by skills and workload), scheduling, priority changes, internal notes, approve / reject / reopen, work orders, week schedule, workers, properties & units (tenancy history), tenants, announcements, documents (AI knowledge sources), reports & analytics, AI assistant, notifications, profile, settings.
- **Tenant mobile:** dashboard, my property, requests, report an issue (photos, AI category suggestion), request details, repair-tracking timeline, announcements, documents, AI assistant, notifications, profile.
- **Worker mobile:** today (stats, availability, schedule), assigned jobs, job details, accept/decline, start, schedule visit, before/after photos, repair notes, complete, schedule, history, notifications.
- **Platform:** SignalR hub + client, SQLite offline cache/outbox, background queue + overdue reminders, caching, Semantic Kernel RAG service, Supabase storage client, Docker files, xUnit tests.

## Documentation

| Document | Contents |
|---|---|
| [RentCare_Documentation.docx](RentCare_Documentation/RentCare_Documentation.docx) | Start here: overview, logins, screens, layers and deployment (Word) |
| [docs/AHMED_BACKEND_HANDOFF.md](docs/AHMED_BACKEND_HANDOFF.md) | Everything needed to connect Supabase and finish the backend, with checklist |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) | Projects, layers, workflow, cross-cutting concerns |
| [docs/DATABASE_SCHEMA.md](docs/DATABASE_SCHEMA.md) | Tables, columns, relationships, RLS, buckets |
| [docs/API_CONTRACTS.md](docs/API_CONTRACTS.md) | Every endpoint with examples |
| [docs/DEVELOPMENT_SETUP.md](docs/DEVELOPMENT_SETUP.md) | Tooling, running, configuration, Docker |
| [docs/IMPLEMENTATION_STATUS.md](docs/IMPLEMENTATION_STATUS.md) | What is done, mocked or pending |
| [docs/RESEARCH_NOTES.md](docs/RESEARCH_NOTES.md) | Reference projects reviewed and licences |
| [RentCare_Documentation/](RentCare_Documentation/) | Word report, real screenshots, diagrams (PNG/SVG + Mermaid sources) |
| [.env.example](.env.example) | Configuration template (no secrets) |

## Repository layout

```
src/        Domain · Application · Infrastructure(.Server/.Offline) · Shared · Web · Mobile · Mobile.Preview · Api
tests/      RentCare.Tests (xUnit)
database/   schema.sql (Supabase)
docker/     Dockerfile.api · Dockerfile.web · nginx.conf     docker-compose.yml
docs/       technical documentation
tools/      screenshot, diagram and report generators
RentCare_Documentation/   report + assets
```

## Licence & attribution
Original code written for this project. Six open-source property-management projects were studied for ideas only (see `docs/RESEARCH_NOTES.md`); none of their code or assets are included. Icons are drawn in the style of the ISC-licensed Lucide set.
