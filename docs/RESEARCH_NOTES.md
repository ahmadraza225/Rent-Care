# Reference project research

Six repositories were cloned into a separate `reference-projects/` folder (outside this repository, not packaged) and reviewed for features, structure, workflows and UI patterns. **No code or assets were copied**; RentCare is an original implementation in .NET.

| Project | Stack | Licence | Used as inspiration for |
|---|---|---|---|
| HomeHub (Anabel-Espinoza) | Node/Express, Sequelize, Handlebars | MIT | Separate landlord/tenant experiences; unit details for tenants; landlord ↔ tenant messaging → RentCare request comments |
| myProperty (kemoycampbell) | SvelteKit, TypeScript | **AGPL-3.0** — not copied | Rental units, tenants, maintenance + work orders as distinct concepts |
| OpenProperty (clawnify) | Vite/React + Workers, SQL schema | MIT | Operational dashboard (occupancy, open/urgent work orders), properties → units, vendor-backed work orders, dense data tables |
| Parcelis | Monorepo (API, web, worker), Postgres | **AGPL-3.0** — not copied | Portfolio organisation, ticket lifecycle, document management, separate background worker |
| FixFlow (MasteraSnackin) | Next.js, Supabase, Clerk, AI SDK | **No licence file** (all rights reserved) — not copied | AI triage (category, severity, safety notes), contractor shortlisting, landlord review flow → RentCare triage + ranked worker suggestions |
| Propertize (zimmoc) | Django | MIT (Start Bootstrap template) | Landlord / tenant / contractor roles, request status + contractor note + scheduled date, latest requests & notices on the dashboard |

## Synthesis → RentCare
- One maintenance aggregate with an explicit **state machine** (most references used loose status fields).
- Three role-specific experiences sharing one design system (web for managers, mobile for tenants and workers).
- Manager triage helped by rule-based AI suggestions and ranked worker recommendations (idea from FixFlow, implemented independently).
- Before/after photos + manager approval step before closing (stronger than the references' single "completed" status).
- Documents doubling as approved knowledge sources for a RAG assistant.
