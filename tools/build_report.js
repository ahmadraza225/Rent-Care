// Builds RentCare_Documentation/RentCare_Project_Report.docx from the real screenshots and rendered diagrams.
// Usage:  npm install docx@9 image-size@1   then   node tools/build_report.js
const fs = require("fs");
const path = require("path");
const sizeOf = require("image-size");
const {
  Document, Packer, Paragraph, TextRun, HeadingLevel, AlignmentType, ImageRun, Table, TableRow, TableCell,
  WidthType, ShadingType, BorderStyle, PageBreak, Header, Footer, PageNumber, TableOfContents, LevelFormat,
  TabStopType, TabStopPosition,
} = require("docx");

const ROOT = path.resolve(__dirname, "..");
const DOC = path.join(ROOT, "RentCare_Documentation");
const OUT = path.join(DOC, "RentCare_Project_Report.docx");

const C = { burgundy: "800021", wine: "881144", rasp: "D1305F", pink: "EC8499", blush: "F9DCDF", navy: "243A66", grey: "6E5F6B" };
const FONT = "Calibri";
const CONTENT_W = 9026; // A4 width 11906 − 2 × 1440 margins (DXA)

let fig = 0, tab = 0;
const figures = [];

// ---------- helpers ----------
const p = (text, opts = {}) => new Paragraph({ spacing: { after: 120, line: 300 }, ...opts, children: runs(text) });
function runs(text) {
  // **bold** support
  return String(text).split(/(\*\*[^*]+\*\*)/).filter(Boolean).map(s =>
    s.startsWith("**") ? new TextRun({ text: s.slice(2, -2), bold: true }) : new TextRun(s));
}
const h1 = t => new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new TextRun(t)], pageBreakBefore: true });
const h2 = t => new Paragraph({ heading: HeadingLevel.HEADING_2, children: [new TextRun(t)] });
const h3 = t => new Paragraph({ heading: HeadingLevel.HEADING_3, children: [new TextRun(t)] });
const bullets = items => items.map(t => new Paragraph({ numbering: { reference: "bullets", level: 0 }, spacing: { after: 60, line: 288 }, children: runs(t) }));
const numbered = items => items.map(t => new Paragraph({ numbering: { reference: "numbers", level: 0 }, spacing: { after: 60, line: 288 }, children: runs(t) }));

function caption(prefix, n, text) {
  return new Paragraph({ alignment: AlignmentType.CENTER, spacing: { before: 60, after: 240 }, keepLines: true,
    children: [new TextRun({ text: `${prefix} ${n}. `, bold: true, color: C.wine, size: 19 }), new TextRun({ text, italics: true, color: C.grey, size: 19 })] });
}

function imageRun(file, maxWidthIn, maxHeightIn) {
  const buf = fs.readFileSync(file);
  const dim = sizeOf(buf);
  let w = maxWidthIn * 96, h = w * dim.height / dim.width;
  if (maxHeightIn && h > maxHeightIn * 96) { h = maxHeightIn * 96; w = h * dim.width / dim.height; }
  return new ImageRun({ type: "png", data: buf, transformation: { width: Math.round(w), height: Math.round(h) },
    altText: { title: path.basename(file), description: path.basename(file), name: path.basename(file) } });
}

function figure(rel, text, maxW = 6.27, maxH = 8.2) {
  const file = path.join(DOC, rel);
  if (!fs.existsSync(file)) throw new Error("Missing image " + rel);
  fig++; figures.push(`Figure ${fig}. ${text}`);
  return [new Paragraph({ alignment: AlignmentType.CENTER, keepNext: true, spacing: { before: 120 }, children: [imageRun(file, maxW, maxH)] }), caption("Figure", fig, text)];
}

const noBorder = { style: BorderStyle.NONE, size: 0, color: "FFFFFF" };
function figurePair(left, right, text) {
  fig++; figures.push(`Figure ${fig}. ${text}`);
  const cellW = CONTENT_W / 2;
  const cell = rel => new TableCell({ width: { size: cellW, type: WidthType.DXA }, borders: { top: noBorder, bottom: noBorder, left: noBorder, right: noBorder },
    children: [new Paragraph({ alignment: AlignmentType.CENTER, children: [imageRun(path.join(DOC, rel), 2.55, 5.6)] })] });
  return [new Table({ width: { size: CONTENT_W, type: WidthType.DXA }, columnWidths: [cellW, cellW], rows: [new TableRow({ cantSplit: true, children: [cell(left), cell(right)] })] }),
    caption("Figure", fig, text)];
}

function table(headers, rows, widths) {
  tab++;
  const total = widths.reduce((a, b) => a + b, 0);
  const border = { style: BorderStyle.SINGLE, size: 4, color: "E3C6CE" };
  const borders = { top: border, bottom: border, left: border, right: border };
  const mk = (t, i, head) => new TableCell({
    width: { size: widths[i], type: WidthType.DXA }, borders,
    shading: head ? { fill: C.burgundy, type: ShadingType.CLEAR, color: "auto" } : undefined,
    margins: { top: 60, bottom: 60, left: 100, right: 100 },
    children: [new Paragraph({ spacing: { after: 0 }, children: [new TextRun({ text: String(t), bold: head, color: head ? "FFFFFF" : undefined, size: 19 })] })],
  });
  return new Table({ width: { size: total, type: WidthType.DXA }, columnWidths: widths,
    rows: [new TableRow({ tableHeader: true, children: headers.map((h, i) => mk(h, i, true)) }), ...rows.map(r => new TableRow({ cantSplit: true, children: r.map((c, i) => mk(c, i, false)) }))] });
}
const tableBlock = (title, headers, rows, widths) => [new Paragraph({ keepNext: true, spacing: { before: 160, after: 80 }, children: [new TextRun({ text: `Table ${tab + 1}. `, bold: true, color: C.wine, size: 19 }), new TextRun({ text: title, italics: true, color: C.grey, size: 19 })] }), table(headers, rows, widths), new Paragraph({ spacing: { after: 120 }, children: [] })];

// ---------- cover ----------
const cover = [
  new Paragraph({ spacing: { before: 1800 }, children: [] }),
  new Paragraph({ alignment: AlignmentType.LEFT, children: [new TextRun({ text: "RentCare", font: FONT, size: 88, bold: true, color: C.burgundy })] }),
  new Paragraph({ spacing: { after: 360 }, border: { bottom: { style: BorderStyle.SINGLE, size: 18, color: C.rasp, space: 8 } },
    children: [new TextRun({ text: "Smart Property Maintenance & Tenant Management System", size: 34, color: C.wine })] }),
  new Paragraph({ spacing: { after: 120 }, children: [new TextRun({ text: "Full-Stack Software Development Project Report", size: 28, color: C.navy, bold: true })] }),
  new Paragraph({ spacing: { after: 1400 }, children: [new TextRun({ text: ".NET MAUI Blazor Hybrid · Blazor WebAssembly PWA · ASP.NET Core · Clean Architecture", size: 22, color: C.grey })] }),
  ...[["Applications", "RentCare Web (managers) · RentCare Mobile (tenants & workers) · RentCare API"],
      ["Repository", "github.com/Usman9374/rentcare"],
      ["Backend integration", "Supabase — handed over to Ahmed (see AHMED_BACKEND_HANDOFF.md)"],
      ["Version / date", "1.0 · 21 December 2026"]].map(([k, v]) => new Paragraph({ spacing: { after: 80 },
        children: [new TextRun({ text: k + ":  ", bold: true, color: C.wine, size: 22 }), new TextRun({ text: v, size: 22, color: C.navy })] })),
  new Paragraph({ spacing: { before: 1200 }, children: [new TextRun({ text: "All screenshots in this report were captured from the running applications using fictional demo data held in memory. They are not connected to a production database.", italics: true, size: 18, color: C.grey })] }),
];

// ---------- body ----------
const body = [];
const add = (...xs) => xs.forEach(x => Array.isArray(x) ? body.push(...x) : body.push(x));

add(h1("1. Project title and overview"),
  p("**RentCare — Smart Property Maintenance & Tenant Management System** is a platform that connects three groups of people around one shared process: the repair of a problem in a rented home. Tenants report problems with photographs and follow their progress; property managers review, prioritise, assign and approve work from a web dashboard; maintenance workers receive jobs on a mobile app, record their progress with notes and before-and-after photographs and close the work."),
  p("The project was built as a .NET full-stack solution that follows Clean Architecture. It consists of two client applications — a Blazor WebAssembly Progressive Web App for managers and a .NET MAUI Blazor Hybrid mobile app for tenants and workers — that share one Razor component library and one design system, plus an ASP.NET Core Web API with SignalR. Business rules live in a domain layer that is independent of any user interface or database."),
  p("The backend data store (Supabase PostgreSQL, Auth and Storage) is prepared but not yet connected: the database schema, EF Core model, API, HTTP clients and integration contracts are complete, and a separate developer (Ahmed) will connect Supabase. Until then every application runs on a realistic, clearly labelled in-memory demonstration dataset."),
  ...figure("Screenshots/Web/02-dashboard.png", "Manager dashboard overview in the web application (demo data)."));

add(h1("2. Problem statement"),
  p("Small and medium property managers typically handle maintenance through phone calls, e-mails and messaging apps. Requests arrive without photographs or access details, are not prioritised consistently, and the tenant has no visibility of what happens after reporting. Managers struggle to see which jobs are overdue, which worker is overloaded, and whether completed work was actually checked. Contractors receive incomplete instructions and have no single place to report progress."),
  p("These gaps cause repeated visits, slow responses to emergencies, disputes about completed work and frustrated tenants. A purpose-built system is needed that captures a complete request once, routes it through a clear and auditable workflow, and keeps every party informed."));

add(h1("3. Project objectives"),
  ...numbered([
    "Provide tenants with a mobile app to report issues with category, priority, photographs, preferred visit time and access instructions, and to track each request on a clear timeline.",
    "Provide property managers with a professional web dashboard to manage properties, units, tenants, workers, maintenance requests and work orders.",
    "Provide maintenance workers with a mobile experience that shows only their assigned jobs and supports accepting, scheduling, progress notes, before/after photos and completion.",
    "Enforce one consistent maintenance workflow (nine statuses) with an audit trail, response-time targets and a manager approval step.",
    "Demonstrate real software-engineering practice: Clean Architecture, SOLID, dependency injection, validation, automated tests and documentation.",
    "Prepare integration points for Supabase PostgreSQL, SQLite offline storage, SignalR real-time updates, background processing, caching and a Semantic Kernel RAG assistant.",
    "Deliver a complete handoff so that the backend can be completed without re-engineering the frontend."]));

add(h1("4. Scope of the project"),
  h2("4.1 In scope"),
  ...bullets(["Web dashboard for managers (21 routes) and mobile UI for tenants and workers (21 routes).",
    "Complete maintenance workflow implemented in the domain layer and exercised by both apps.",
    "ASP.NET Core API (≈80 endpoints), JWT authentication with role policies and RFC 7807 errors.",
    "Service abstractions with interchangeable demo (in-memory) and HTTP implementations.",
    "Supabase PostgreSQL schema with indexes, Row Level Security policies and storage buckets.",
    "SignalR hub and client, SQLite offline cache and outbox, background queue, caching, AI assistant with retrieval-augmented answers.",
    "Docker configuration, 57 xUnit tests, technical documentation and this report."]),
  h2("4.2 Out of scope for this delivery"),
  ...bullets(["Connecting Supabase and writing database-backed service implementations (assigned to Ahmed).",
    "Rent collection, payments and accounting.", "Native push notifications and e-mail delivery providers.",
    "Publishing to app stores (Android and iOS builds require the full MAUI workload and SDKs)."]));

add(h1("5. Functional requirements"),
  ...tableBlock("Functional requirements by role", ["ID", "Role", "Requirement", "Status"], [
    ["FR-01", "All", "Register with an invitation code, sign in, reset password, sign out", "Demo auth"],
    ["FR-02", "All", "Role-based navigation and access control", "Done"],
    ["FR-03", "Tenant", "View property, unit, lease and manager contacts", "Done"],
    ["FR-04", "Tenant", "Create a request with category, priority, photos, visit date, access details", "Done"],
    ["FR-05", "Tenant", "Track request status on a timeline, comment, add photos, withdraw", "Done"],
    ["FR-06", "Tenant", "Read announcements and documents; ask the AI assistant", "Done"],
    ["FR-07", "Manager", "Dashboard with KPIs, recent requests, activity, charts and workload", "Done"],
    ["FR-08", "Manager", "Manage properties, units, tenancies, tenants and workers", "Done"],
    ["FR-09", "Manager", "Search, filter, sort and export maintenance requests", "Done"],
    ["FR-10", "Manager", "Review, prioritise, assign, schedule, add internal notes", "Done"],
    ["FR-11", "Manager", "Approve, reject or reopen requests", "Done"],
    ["FR-12", "Manager", "Publish announcements, manage documents and AI knowledge sources", "Done"],
    ["FR-13", "Manager", "Reports: volumes, SLA compliance, reopen rate, worker performance", "Done"],
    ["FR-14", "Worker", "See only assigned jobs; accept or decline", "Done"],
    ["FR-15", "Worker", "Schedule visit, start work, add notes, upload before/after photos, complete", "Done"],
    ["FR-16", "Worker", "View schedule and job history; set availability", "Done"],
    ["FR-17", "All", "In-app notifications and real-time updates", "Done (demo bus / SignalR)"],
  ], [900, 1100, 5426, 1600]));

add(h1("6. Non-functional requirements"),
  ...tableBlock("Non-functional requirements", ["Quality", "Requirement and how it is met"], [
    ["Maintainability", "Clean Architecture with eleven projects; UI depends only on Application interfaces; no mock data inside Razor files."],
    ["Security", "JWT bearer authentication, role policies, row-level checks in services, Supabase RLS policies, secrets only in environment variables."],
    ["Usability", "Consistent design system, clear status language, loading/empty/error states, confirmation dialogs, validation messages."],
    ["Responsiveness", "Web layout adapts down to tablet and phone widths; mobile UI is designed for 360–430 px screens with safe-area support."],
    ["Performance", "Paged queries, debounced search, memory cache, small WebAssembly client (server libraries kept out of the client)."],
    ["Reliability", "Domain state machine prevents invalid transitions; offline outbox for worker notes; automatic SignalR reconnect."],
    ["Testability", "57 automated tests covering domain, validation, workflow, storage and HTTP API."],
    ["Portability", "Web runs in any modern browser as a PWA; mobile host targets Windows today and Android/iOS with the full workload."],
  ], [2000, 7026]));

add(h1("7. Technology stack"),
  ...tableBlock("Technology stack", ["Technology", "Where it is used"], [
    ["C# / .NET 10", "All projects"], [".NET MAUI Blazor Hybrid", "RentCare.Mobile — native host with BlazorWebView"],
    ["Blazor WebAssembly PWA", "RentCare.Web (manager dashboard) and RentCare.Mobile.Preview"],
    ["Razor Class Library", "RentCare.Shared — design system, components, mobile screens"],
    ["ASP.NET Core Web API", "RentCare.Api — minimal APIs, JWT, OpenAPI, problem details"],
    ["Entity Framework Core 10 + Npgsql", "RentCareDbContext mapped to the Supabase schema"],
    ["Supabase PostgreSQL / Auth / Storage", "Target data platform (schema, RLS, buckets prepared)"],
    ["SQLite", "Offline cache and outbox on mobile"], ["SignalR", "Real-time hub /hubs/maintenance and clients"],
    ["Semantic Kernel 1.83", "RAG assistant service (OpenAI / Azure OpenAI)"], ["Docker", "API and web images, docker-compose"],
    ["xUnit + WebApplicationFactory", "Unit and integration tests"],
  ], [3300, 5726]));

add(h1("8. System architecture"),
  p("Figure 2 shows the main runtime components. Both clients reuse the same Razor UI library and talk to the API over HTTPS with JSON and to the SignalR hub over WebSockets. The API is the only component that holds Supabase service credentials. The mobile app keeps an SQLite cache for offline use. The AI assistant retrieves approved documents and, when configured, calls a language model through Semantic Kernel."),
  ...figure("Diagrams/Architecture/01-system-architecture.png", "Overall system architecture."),
  p("Deployment (Figure 3) packages the API in an ASP.NET Core container and the web dashboard as static files served by nginx. Mobile devices connect directly to the API."),
  ...figure("Diagrams/Architecture/08-deployment.png", "Deployment architecture.", 6.27, 6.5));

add(h1("9. Clean Architecture explanation"),
  p("The solution follows the dependency rule: source code dependencies point only inwards. The **Domain** layer contains entities (users, properties, units, tenants, tenancies, workers, maintenance requests, work orders, attachments, updates, notifications, notices, documents, audit logs) and the MaintenanceWorkflow state machine, with no external dependencies. The **Application** layer defines what the system can do — service interfaces, data-transfer objects, request models with validation rules and platform abstractions such as caching, offline storage, real-time messaging and file storage."),
  p("The **Infrastructure** layer implements those interfaces and is split in three so that each client only ships what it needs: a client-safe library (demo services, HTTP clients, SignalR client, caching, retrieval), a server library (EF Core, Semantic Kernel, background jobs, Supabase storage) and a device library (SQLite). The **Presentation** layer contains the web app, the MAUI app, the mobile preview host, the API and the shared Razor library."),
  ...figure("Diagrams/Architecture/02-clean-architecture.png", "Clean Architecture layers and projects.", 6.27, 5),
  p("SOLID principles are applied throughout: each service has a single responsibility; new data sources are added as new implementations without changing callers (open/closed); demo and HTTP implementations are substitutable (Liskov); interfaces are small and role-focused (interface segregation); and Razor components depend only on abstractions resolved by dependency injection (dependency inversion)."));

add(h1("10. User roles and permissions"),
  ...tableBlock("Role permissions", ["Capability", "Tenant", "Worker", "Manager / Admin"], [
    ["Report a maintenance request", "Yes (own unit)", "No", "No (handled via tenant)"],
    ["View requests", "Own only", "Assigned jobs only", "All"],
    ["See internal notes", "No", "No", "Yes"],
    ["Assign / schedule / change priority", "No", "Schedule own visits", "Yes"],
    ["Accept, start, complete work", "No", "Own jobs", "No"],
    ["Approve / reject / reopen", "No", "No", "Yes"],
    ["Manage properties, units, tenants, workers", "No", "No", "Yes"],
    ["Announcements and documents", "Read relevant", "Read worker documents", "Create and manage"],
    ["Reports and analytics", "No", "Own history", "Yes"],
  ], [3200, 1800, 2026, 2000]),
  p("Permissions are enforced three times: by API authorisation policies (Staff, Worker, Tenant), by row-level checks inside every service, and by Supabase Row Level Security policies for any direct database access."),
  ...figure("Diagrams/UML/03-use-cases.png", "Use case diagram.", 6.27, 7.5));

add(h1("11. System modules"),
  ...tableBlock("System modules", ["Module", "Description"], [
    ["Identity", "Login, registration with invitation codes, password reset, session persistence, role-based routing."],
    ["Portfolio", "Properties, units, tenancy history, occupancy."], ["Tenants", "Tenant profiles, leases, emergency contacts, maintenance history."],
    ["Workers", "Profiles, specialisations, availability, capacity, workload, performance."],
    ["Maintenance", "Requests, photos, status workflow, timeline, notes, priorities, SLA tracking."],
    ["Work orders", "Assignment, scheduling, progress updates, before/after photos, completion."],
    ["Communication", "Notifications, real-time events, property announcements."],
    ["Documents & AI", "Document library, knowledge-source approval, RAG assistant, triage suggestions, request summaries."],
    ["Reporting", "Dashboards and analytics for managers, tenants and workers."],
    ["Platform", "Caching, offline storage and sync, background jobs, file storage, audit logging."],
  ], [2200, 6826]));

add(h1("12. Application workflows"),
  p("The central workflow follows a tenant-reported leaking bathroom pipe from submission to final notification. Each step is enforced by the domain state machine (Figure 7) and is visible to all participants."),
  ...numbered(["Tenant submits the request with photographs (status **Submitted**); a unique reference such as RC-1041 is created.",
    "Managers receive a notification and a real-time alert; a manager reviews the request (**Under review**).",
    "The manager assigns a plumber chosen from a list ranked by skill, availability and workload (**Assigned**).",
    "The worker receives the job, accepts it (**Accepted**) and starts work on site (**In progress**).",
    "The worker uploads before and after photographs and repair notes, then marks the job complete (**Completed**). Completion is blocked until at least one after photo exists.",
    "The manager reviews the evidence and approves (**Approved**) or reopens it (**Reopened**). Requests can also be **Rejected** with a reason.",
    "The tenant receives the final notification and the request timeline shows every step with time and actor."]),
  ...figure("Diagrams/Workflows/05-maintenance-workflow.png", "Maintenance request state machine.", 6.27, 7),
  ...figure("Diagrams/UML/06-sequence-submit-request.png", "Sequence diagram — submitting a maintenance request.", 6.27, 7.5),
  ...figure("Diagrams/UML/07-sequence-assign-worker.png", "Sequence diagram — assigning a worker.", 6.27, 7.5),
  ...figure("Diagrams/Workflows/09-navigation.png", "Application navigation structure.", 6.27, 8));

add(h1("13. Database design"),
  p("The database targets Supabase PostgreSQL and contains seventeen tables. Identifiers are UUIDs, and the users table shares its primary key with Supabase Auth. Enumerations are stored as text with CHECK constraints that match the C# enum names, which keeps SQL readable and maps directly to EF Core value conversions. A partial unique index guarantees that a request has only one active work order at a time, while past work orders are kept for history."),
  ...figure("Diagrams/Database/04-erd.png", "Entity Relationship Diagram.", 6.27, 8.3),
  ...tableBlock("Main tables", ["Table", "Purpose", "Key relationships"], [
    ["users", "Profile and role for each auth user", "1–1 auth.users; 1–* notifications"],
    ["properties / units", "Portfolio structure", "property 1–* units"],
    ["tenants / tenancies", "Residents and lease history", "unit 1–* tenancies; tenant 1–* tenancies"],
    ["workers", "Maintenance staff and contractors", "1–* work_orders"],
    ["maintenance_requests", "Repair requests (aggregate root)", "tenant, unit, property; 1–* attachments, history, notes"],
    ["work_orders / work_updates", "Assignments and progress", "request 1–* work orders; work order 1–* updates"],
    ["request_attachments", "Photos in Supabase Storage", "request, optional work order"],
    ["notifications / property_notices", "Communication", "user / property"],
    ["documents / document_chunks", "Library and RAG embeddings", "document 1–* chunks (pgvector)"],
    ["audit_logs", "Audit trail", "user"],
  ], [2500, 3200, 3326]));

add(h1("14. API architecture"),
  p("The API uses ASP.NET Core minimal endpoints grouped by area. Each endpoint is a thin adapter over an Application interface, so the same business logic serves both demo and production modes. Requests and responses use camelCase JSON with enums as strings. Errors are returned as RFC 7807 problem details with a machine-readable code and per-field validation errors (HTTP 422). Authentication uses JWT bearer tokens; in production these are issued by Supabase Auth and validated with the project's JWT secret. The SignalR hub at /hubs/maintenance pushes five event types: RequestCreated, WorkerAssigned, WorkOrderStatusChanged, RepairCompleted and NotificationCreated."),
  ...tableBlock("Endpoint groups", ["Group", "Examples"], [
    ["Auth", "POST /api/auth/login, /register, /refresh, /forgot-password; GET/PUT /api/auth/me"],
    ["Properties & units", "GET/POST /api/properties, GET /api/properties/{id}/units, PUT /api/units/{id}"],
    ["Tenants & workers", "GET /api/tenants, GET /api/tenants/me/home, GET /api/workers/suggestions?category="],
    ["Maintenance", "GET/POST /api/maintenance, POST /api/maintenance/{id}/assign | approve | reject | reopen"],
    ["Work orders", "GET /api/work-orders/mine, POST /api/work-orders/{id}/accept | start | photos | complete"],
    ["Communication", "GET /api/notifications, PUT /api/notifications/{id}/read, GET/POST /api/notices, /api/documents"],
    ["Insights & AI", "GET /api/dashboard/manager, GET /api/reports, POST /api/ai/ask, POST /api/ai/triage"],
  ], [2300, 6726]),
  p("The complete contract with request and response examples captured from the running API is provided in API_CONTRACTS.md."));

add(h1("15. UI/UX design"),
  p("The interface was designed to feel like a commercial SaaS product rather than a template. A single design system defines colour tokens, typography, spacing, radii and shadows, and is shared by the web and mobile applications. The palette uses deep burgundy (#800021) and wine (#881144) for navigation and hero areas, raspberry (#D1305F) as the action colour, pink (#EC8499), hot pink (#FF69B4) and blush (#F9DCDF) for highlights and soft surfaces, and navy (#243A66) for headings and data. Status colours are subtle and consistent: the same tone is used for a status in a badge, a timeline and a chart."),
  p("Every data view handles loading (skeletons), empty and error states through a reusable Loadable component. Destructive and workflow actions use confirmation dialogs, some requiring a reason. Forms validate on the client with the same rules the server enforces. The web dashboard uses a sidebar layout with a global search and notification centre; the mobile app uses an app bar, a bottom tab bar specific to each role, bottom sheets for dialogs and a sticky action bar on job details."),
  h2("15.1 Web dashboard (property manager)"),
  ...figure("Screenshots/Web/01-login.png", "Web sign-in with demo account shortcuts."),
  ...figure("Screenshots/Web/03-maintenance-requests.png", "Maintenance request management with views, search and filters."),
  ...figure("Screenshots/Web/04-request-details-submitted.png", "Request details for a newly submitted request."),
  ...figure("Screenshots/Web/05-assign-worker-dialog.png", "Work order assignment — workers ranked by specialisation, availability and workload."),
  ...figure("Screenshots/Web/07-request-awaiting-approval.png", "Completed job awaiting manager approval with before/after photos and timeline.", 6.27, 8.6),
  ...figure("Screenshots/Web/08-work-orders.png", "Work order management."),
  ...figure("Screenshots/Web/09-worker-schedule.png", "Worker scheduling — weekly view by worker."),
  ...figure("Screenshots/Web/10-workers.png", "Worker management with workload meters."),
  ...figure("Screenshots/Web/11-worker-details.png", "Worker details with current jobs and previous work.", 6.27, 8.6),
  ...figure("Screenshots/Web/13-properties.png", "Property management."),
  ...figure("Screenshots/Web/14-property-details.png", "Property details with unit management."),
  ...figure("Screenshots/Web/16-tenants.png", "Tenant management."),
  ...figure("Screenshots/Web/17-announcements.png", "Property announcements."),
  ...figure("Screenshots/Web/18-documents.png", "Documents and AI knowledge sources."),
  ...figure("Screenshots/Web/19-reports.png", "Reports and analytics.", 6.27, 8.6),
  ...figure("Screenshots/Web/20-ai-assistant.png", "AI assistant answering from approved documents with citations."),
  ...figure("Screenshots/Web/12-add-worker-validation.png", "Form validation in the add-worker dialog."),
  ...figure("Screenshots/Web/24-dashboard-tablet.png", "Responsive layout at tablet width.", 5, 8),
  h2("15.2 Mobile app — tenant"),
  p("The following mobile screenshots show the shared mobile Razor UI rendered by the browser preview host at a 390 × 844 phone viewport. The same components run inside the .NET MAUI app (Figure " + (fig + 1) + ")."),
  ...figure("Screenshots/Other/maui-windows-login.png", "The native .NET MAUI Blazor Hybrid app running on Windows.", 2.6, 5.5),
  ...figurePair("Screenshots/Mobile/01-login.png", "Screenshots/Mobile/02-register-validation.png", "Mobile sign-in and registration with validation."),
  ...figurePair("Screenshots/Mobile/04-tenant-dashboard.png", "Screenshots/Mobile/05-my-property.png", "Tenant dashboard and My property."),
  ...figurePair("Screenshots/Mobile/07-create-request.png", "Screenshots/Mobile/08-request-submitted.png", "Creating a request with AI category suggestion, and the submitted request."),
  ...figurePair("Screenshots/Mobile/06-tenant-requests.png", "Screenshots/Mobile/10-request-details-in-progress.png", "Tenant request list and request details with technician."),
  ...figurePair("Screenshots/Mobile/09-repair-tracking-timeline.png", "Screenshots/Mobile/11-tenant-notifications.png", "Repair tracking timeline and notifications."),
  ...figurePair("Screenshots/Mobile/12-announcements.png", "Screenshots/Mobile/14-ai-assistant.png", "Property announcements and the AI maintenance assistant."),
  h2("15.3 Mobile app — maintenance worker"),
  ...figurePair("Screenshots/Mobile/20-worker-dashboard.png", "Screenshots/Mobile/21-assigned-jobs.png", "Worker dashboard and assigned jobs."),
  ...figurePair("Screenshots/Mobile/22-job-details-pending.png", "Screenshots/Mobile/23-job-accepted.png", "Job details before and after acceptance."),
  ...figurePair("Screenshots/Mobile/24-schedule-visit.png", "Screenshots/Mobile/25-upload-photos.png", "Scheduling a visit and uploading photographs."),
  ...figurePair("Screenshots/Mobile/27-complete-job-dialog.png", "Screenshots/Mobile/29-worker-schedule.png", "Completing a job and the worker schedule."),
  ...figurePair("Screenshots/Mobile/28-job-before-photo.png", "Screenshots/Mobile/30-job-history.png", "Job with before photo and job history."));

add(h1("16. AI and RAG integration"),
  p("RentCare includes an AI maintenance assistant for tenants, workers and managers, built around retrieval-augmented generation (RAG). Managers decide which documents are approved knowledge sources. When a question is asked, the retriever selects the most relevant passages from approved documents that the user's role is allowed to see; the answer is then produced from those passages and shows its sources."),
  ...bullets(["**Implemented and demonstrated:** a lexical BM25 retriever over approved documents with role-based visibility, extractive answers with citations, rule-based triage that suggests category, priority and safety advice, and request-history summaries.",
    "**Implemented, not yet run against a live model:** SemanticKernelAIService, which grounds a chat prompt in the retrieved passages, instructs the model to answer only from sources and falls back to retrieval-only answers on failure. It activates when an OpenAI or Azure OpenAI key is configured.",
    "**Prepared for the backend:** a pgvector table for document chunks, a similarity search function and a documented plan for text extraction and embeddings."]),
  p("The interface states the current mode (\"Demo retrieval · no LLM connected\") so that users are never misled about how answers are produced."));

add(h1("17. Security considerations"),
  ...bullets(["Authentication with short-lived JWT access tokens and refresh tokens; Supabase JWT validation configured in the API.",
    "Authorisation by role policies at the API and row-level checks in services; workers cannot see other workers' jobs (a 404 is returned to avoid revealing them); tenants never receive internal notes or other tenants' contact details.",
    "Supabase Row Level Security policies on every table and storage bucket for defence in depth; the service-role key stays on the server.",
    "Input validation on client and server with the same DataAnnotations rules; file type and size limits for uploads.",
    "No secrets in source control: configuration through environment variables and .env (ignored by Git), with .env.example as a template.",
    "Audit log entries for all changes; RFC 7807 errors that do not leak stack traces.",
    "Known limitation: demo authentication uses a shared demo password and must never be enabled in production."]));

add(h1("18. Testing and verification"),
  p("Automated tests were written with xUnit and run with dotnet test. All 57 tests pass."),
  ...tableBlock("Automated test coverage", ["Area", "What is tested"], [
    ["Domain", "Allowed and blocked status transitions, history recording, resolution time, SLA targets, worker skills."],
    ["Validation", "Maintenance request rules, past dates, registration password rules, property code format, worker specialisations."],
    ["Workflow", "Full three-role workflow from tenant report to manager approval and tenant notification; reopen; after-photo rule; off-duty assignment rule."],
    ["Access rules", "Workers see only their jobs; tenants see only their requests and cannot manage; internal notes hidden."],
    ["Platform", "Triage rules, knowledge retrieval with role visibility, assistant answers, cache invalidation, SQLite cache and outbox."],
    ["API", "Health, 401 without token, problem details for bad credentials, role policies (403), validation (422), workflow over HTTP."],
  ], [2000, 7026]),
  p("Manual and scripted verification: the solution builds with zero errors and zero warnings; the web dashboard, the mobile preview and the native MAUI Windows app were launched; a Playwright script navigated through the important flows (login, request triage, assignment, approval, tenant request submission, worker accept–start–note–complete) and captured the 61 screenshots used in this report. The Docker images and the SQL script have not been executed because no Docker daemon or Supabase project was available on the build machine."));

add(h1("19. Current implementation status"),
  ...tableBlock("Implementation status", ["Area", "Status"], [
    ["Web dashboard, mobile UI, MAUI Windows host", "Implemented and verified"],
    ["Maintenance workflow and business rules", "Implemented and tested"],
    ["API endpoints, JWT, role policies", "Implemented and tested (demo tokens)"],
    ["HTTP client services, SignalR client and hub", "Implemented"],
    ["SQLite offline cache and outbox", "Implemented and tested; automatic offline fallback pending"],
    ["AI assistant", "Retrieval-only mode working; LLM mode implemented but untested"],
    ["Supabase database, auth and storage", "Prepared (schema, EF model, clients) — not connected"],
    ["E-mail and push notifications", "Abstractions only"], ["Docker", "Files written, not built"],
    ["Android / iOS builds", "Supported by project configuration, not built"],
  ], [4500, 4526]));

add(h1("20. Backend integration requirements"),
  p("The backend handoff document (AHMED_BACKEND_HANDOFF.md) explains every remaining task in detail. In summary, the backend developer needs to:"),
  ...numbered(["Create the Supabase project and run database/schema.sql (tables, indexes, RLS, storage buckets).",
    "Configure environment variables for the API (URL, service-role key, JWT secret, connection string).",
    "Replace demo login, registration and refresh endpoints with Supabase Auth calls.",
    "Implement EF Core versions of the ten application services by porting the demo services' business rules.",
    "Store photos and documents in Supabase Storage and return signed URLs.",
    "Connect Semantic Kernel to an LLM and add embeddings with pgvector for RAG.",
    "Switch both clients to API mode, deploy with Docker and add database integration tests."]));

add(h1("21. Limitations"),
  ...bullets(["Data is held in memory in demo mode and resets when an application restarts; web, mobile preview and API each hold their own copy unless clients use API mode.",
    "Seeded photographs are generated illustrations labelled \"DEMO IMAGE\"; uploaded photos are kept in memory only.",
    "Document files are not stored in demo mode, only their metadata.",
    "No live language model was connected, so AI answers in the demonstration are extracts from approved documents.",
    "Notification preferences are kept for the session only; push and e-mail delivery are not implemented.",
    "The mobile app was built and run on Windows; Android and iOS builds were not produced.",
    "Docker images and the Supabase SQL script were written but not executed in this environment."]));

add(h1("22. Future improvements"),
  ...bullets(["Supabase-backed persistence and authentication (in progress with Ahmed).",
    "Push notifications (Firebase Cloud Messaging / APNs) and e-mail/SMS alerts.",
    "Automatic offline mode with cached screens and queued photo uploads.",
    "Embeddings-based RAG with pgvector and LLM-generated triage using structured output.",
    "Contractor quotes, invoices and cost tracking per work order.",
    "Tenant satisfaction ratings after approval; preventive maintenance schedules (boiler services, gas safety).",
    "Multi-organisation support and an administrator console; localisation."]));

add(h1("23. Conclusion"),
  p("RentCare delivers a complete, coherent property maintenance product across a web dashboard and a mobile app, built on a .NET Clean Architecture with a strict domain workflow, shared UI components and a well-defined API. The full maintenance lifecycle — from a tenant's report to a manager's approval — works end to end in the demonstration environment and is covered by automated tests."),
  p("The remaining work is clearly bounded: connecting Supabase behind interfaces that already exist. Because every page depends only on application interfaces and the HTTP clients, API, schema and documentation are in place, the backend can be completed without changing the user interface."));

add(h1("24. References"),
  ...bullets(["Microsoft Learn — .NET MAUI, Blazor, ASP.NET Core, SignalR and Entity Framework Core documentation.",
    "Microsoft Semantic Kernel documentation.", "Supabase documentation — Auth, Database (Row Level Security) and Storage.",
    "Martin, R. C. (2017) Clean Architecture: A Craftsman's Guide to Software Structure and Design. Prentice Hall.",
    "Reference projects reviewed for ideas (no code reused): HomeHub (MIT), myProperty (AGPL-3.0), OpenProperty (MIT), Parcelis (AGPL-3.0), FixFlow (no licence), Propertize (MIT). See RESEARCH_NOTES.md.",
    "RFC 7807 — Problem Details for HTTP APIs."]));

// ---------- list of figures ----------
const lof = [new Paragraph({ heading: HeadingLevel.HEADING_1, pageBreakBefore: true, children: [new TextRun("List of figures")] }),
  ...figures.map(f => new Paragraph({ spacing: { after: 40 }, children: [new TextRun({ text: f, size: 20 })] }))];

const doc = new Document({
  features: { updateFields: true },
  creator: "RentCare Team", title: "RentCare Project Report", description: "Smart Property Maintenance & Tenant Management System",
  styles: {
    default: { document: { run: { font: FONT, size: 22, color: "2B2633" } } },
    paragraphStyles: [
      { id: "Heading1", name: "Heading 1", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { font: FONT, size: 34, bold: true, color: C.burgundy }, paragraph: { spacing: { before: 120, after: 200 }, keepNext: true, outlineLevel: 0,
          border: { bottom: { style: BorderStyle.SINGLE, size: 8, color: C.pink, space: 4 } } } },
      { id: "Heading2", name: "Heading 2", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { font: FONT, size: 27, bold: true, color: C.wine }, paragraph: { spacing: { before: 240, after: 120 }, keepNext: true, outlineLevel: 1 } },
      { id: "Heading3", name: "Heading 3", basedOn: "Normal", next: "Normal", quickFormat: true,
        run: { font: FONT, size: 24, bold: true, color: C.navy }, paragraph: { spacing: { before: 200, after: 80 }, keepNext: true, outlineLevel: 2 } },
    ],
  },
  numbering: { config: [
    { reference: "bullets", levels: [{ level: 0, format: LevelFormat.BULLET, text: "•", alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 540, hanging: 270 } } } }] },
    { reference: "numbers", levels: [{ level: 0, format: LevelFormat.DECIMAL, text: "%1.", alignment: AlignmentType.LEFT, style: { paragraph: { indent: { left: 540, hanging: 340 } } } }] },
  ] },
  sections: [
    { properties: { page: { margin: { top: 1440, bottom: 1440, left: 1440, right: 1440 } }, titlePage: true }, children: cover },
    { properties: { page: { margin: { top: 1440, bottom: 1440, left: 1440, right: 1440 } } },
      headers: { default: new Header({ children: [new Paragraph({ border: { bottom: { style: BorderStyle.SINGLE, size: 4, color: C.pink, space: 4 } },
        tabStops: [{ type: TabStopType.RIGHT, position: TabStopPosition.MAX }],
        children: [new TextRun({ text: "RentCare — Project Report", size: 18, color: C.wine, bold: true }), new TextRun({ text: "\tSmart Property Maintenance & Tenant Management", size: 18, color: C.grey })] })] }) },
      footers: { default: new Footer({ children: [new Paragraph({ alignment: AlignmentType.CENTER,
        children: [new TextRun({ text: "Page ", size: 18, color: C.grey }), new TextRun({ children: [PageNumber.CURRENT], size: 18, color: C.grey }),
          new TextRun({ text: " of ", size: 18, color: C.grey }), new TextRun({ children: [PageNumber.TOTAL_PAGES], size: 18, color: C.grey })] })] }) },
      children: [
        new Paragraph({ heading: HeadingLevel.HEADING_1, children: [new TextRun("Table of contents")] }),
        new TableOfContents("Table of contents", { hyperlink: true, headingStyleRange: "1-2" }),
        new Paragraph({ spacing: { before: 120 }, children: [new TextRun({ text: "Right-click the table and choose Update Field if page numbers are not shown.", italics: true, size: 18, color: C.grey })] }),
        ...body, ...lof,
      ] },
  ],
});

Packer.toBuffer(doc).then(buf => { fs.writeFileSync(OUT, buf); console.log(`Wrote ${OUT} (${figures.length} figures, ${tab} tables, ${(buf.length / 1048576).toFixed(1)} MB)`); });
