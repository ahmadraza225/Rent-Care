# Implementation status

Legend: ✅ implemented & verified · 🟡 implemented, demo data / not verified end-to-end · ⏳ pending backend work (Ahmed) · ❌ not implemented

## Applications

| Item | Status | Evidence |
|---|---|---|
| Web dashboard (Blazor WASM PWA) — 21 routes | ✅ | Builds clean; 30 real screenshots; manual + scripted navigation |
| Mobile UI (shared Razor) — 21 routes | ✅ | 30 real screenshots via preview host |
| MAUI Blazor Hybrid host (Windows) | ✅ | Built and launched; screenshot `Screenshots/Other/maui-windows-login.png` |
| MAUI Android / iOS | ⏳ | Project supports them (`-p:RentCareAllPlatforms=true`); not built — workload/SDKs absent |
| ASP.NET Core API (~80 endpoints) | ✅ | Integration tests (auth, policies, validation, workflow over HTTP) |

## Features

| Feature | Status | Notes |
|---|---|---|
| Login / registration (invite code) / forgot password | ✅ | Supabase Auth through the API; demo auth for local use. Reset emails to outside addresses need custom SMTP |
| Role-based navigation (tenant / worker / manager) | ✅ | Web blocks non-staff; mobile tab bars per role |
| Session persistence | ✅ | sessionStorage (web), SecureStorage (MAUI) |
| Create maintenance request (category, priority, photos, visit date, access) | ✅ | Validation client + server |
| AI triage suggestion (category/priority/safety) | ✅ | Rule-based; LLM explanation optional |
| Full 9-status workflow + timeline | ✅ | Domain state machine; tested end-to-end |
| Manager: filter/search/sort/page requests, CSV export | ✅ | |
| Manager: assign (ranked workers), schedule, priority, notes, approve, reject, reopen | ✅ | |
| Worker: accept/decline, start, schedule visit, notes, before/after photos, complete | ✅ | After-photo rule enforced |
| Workers only see their jobs; tenants only their requests; internal notes hidden | ✅ | Tests + RLS policies |
| Properties, units, tenancy history, tenants, workers CRUD | ✅ | Demo store |
| Worker scheduling (week grid) + mobile agenda | ✅ | |
| Announcements (notify tenants), documents (knowledge-source toggle) | 🟡 | Document files not stored (metadata only) |
| Reports & analytics (SLA, reopen rate, per month/category/priority/property, worker performance) | ✅ | Calculated from demo data |
| Notifications (in-app, unread badges, mark read) | ✅ | Push/email ⏳ |
| Real-time updates | 🟡 | Demo: in-process bus ✅. SignalR hub/client implemented; cross-process verified only through code paths, not a long-running test |
| Offline cache + outbox (SQLite) | 🟡 | Store + sync tested; automatic offline fallback in pages ⏳ |
| AI assistant (RAG) | 🟡 | Retrieval-only answers with citations ✅; Semantic Kernel + LLM untested (no key) ⏳; pgvector ⏳ |
| Caching | ✅ | Memory cache + decorator (API) |
| Background jobs | 🟡 | Queue + reminder scanner run; email sender only logs ⏳ |
| Supabase PostgreSQL persistence | ✅ | EF Core data session, one transaction per write; see DEPLOYMENT.md |
| Supabase Storage | ✅ | Private buckets, signed links for photos and documents |
| Docker | 🟡 | Dockerfiles + compose written; not built (daemon unavailable) |
| Automated tests | ✅ | 57/57 passing |

## What is mocked (demo data)
All data comes from `DemoDataStore` (in memory, fictional, resets on restart): 4 properties, 72 units, ~65 tenants, 8 workers, 40 maintenance requests with consistent histories, 6 announcements, 11 documents (6 with policy text for the assistant), notifications. Seeded photos are generated illustrations labelled "DEMO IMAGE". The UI shows a permanent "Demo environment" banner.

## Build & test results (handoff build)
- `dotnet build RentCare.sln` → **0 errors, 0 warnings** (11 projects, incl. MAUI Windows).
- `dotnet test` → **57 passed, 0 failed**.
