# RentCare database schema

Target: **Supabase PostgreSQL**. DDL: [`database/schema.sql`](../database/schema.sql) · EF Core model: `src/RentCare.Infrastructure.Server/Persistence/RentCareDbContext.cs` (same snake_case names; enums stored as text).

ER diagram: `RentCare_Documentation/Diagrams/Database/04-erd.png` (source `Diagrams/Source/04-erd.mmd`).


## Relationships

| Parent | Child | Cardinality | On delete |
|---|---|---|---|
| auth.users | users | 1–1 | cascade |
| users | tenants / workers | 1–0..1 | cascade |
| properties | units | 1–* | cascade |
| units | tenancies | 1–* (history) | restrict |
| tenants | tenancies | 1–* | cascade |
| tenants | maintenance_requests | 1–* | restrict |
| units / properties | maintenance_requests | 1–* | restrict |
| maintenance_requests | request_attachments / request_status_history / request_notes | 1–* | cascade |
| maintenance_requests | work_orders | 1–* (one active) | cascade |
| workers | work_orders | 1–* | restrict |
| work_orders | work_updates | 1–* | cascade |
| users | notifications | 1–* | cascade |
| properties | property_notices | 1–* (null = all) | cascade |
| documents | document_chunks | 1–* | cascade |

## Enumerations (text + CHECK)

| Table.column | Values |
|---|---|
| `users.role` | Tenant, Worker, Manager, Admin |
| `properties.type` | ApartmentBuilding, Townhouse, MixedUse, StudentHousing |
| `units.status` | Vacant, Occupied, UnderMaintenance |
| `workers.availability` | Available, Busy, OffDuty |
| `maintenance_requests.category` | Plumbing, Electrical, AirConditioning, Heating, Appliances, StructuralDamage, Cleaning, PestControl, Other |
| `maintenance_requests.priority` | Low, Medium, High, Emergency |
| `maintenance_requests.status` | Submitted, UnderReview, Assigned, Accepted, InProgress, Completed, Approved, Rejected, Reopened |
| `work_orders.status` | Pending, Accepted, Declined, InProgress, Completed, Closed, Cancelled |
| `request_attachments.kind` | IssuePhoto, BeforePhoto, AfterPhoto, Document |
| `work_updates.type` | StatusChange, Note, Photo, Schedule |
| `notifications.type` | RequestSubmitted, WorkerAssigned, StatusChanged, RepairCompleted, RequestApproved, RequestReopened, Announcement, System |
| `property_notices.category` | General, Maintenance, Safety, Event |
| `documents.category` | Lease, Policy, Manual, Inspection, Invoice, Other |
| `documents.visibility` | ManagersOnly, Tenants, Workers, Everyone |

## Tables

### `users`

Application profile for every Supabase Auth user; holds the role.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key references auth.users(id) on delete cascade |
| `email` | text | not null unique |
| `full_name` | text | not null check (char_length(full_name) between 1 and 80) |
| `phone` | text |  |
| `role` | text | not null default 'Tenant' check (role in ('Tenant','Worker','Manager','Admin')) |
| `avatar_url` | text |  |
| `is_active` | boolean | not null default true |
| `last_login_at` | timestamptz |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `properties`

Buildings in the portfolio.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `name` | text | not null check (char_length(name) <= 100) |
| `code` | text | not null unique check (code ~ '^[A-Z]{2,5}$') |
| `address_line` | text | not null |
| `city` | text | not null |
| `postal_code` | text | not null |
| `type` | text | not null default 'ApartmentBuilding' check (type in ('ApartmentBuilding','Townhouse','MixedUse','StudentHousing')) |
| `year_built` | int | check (year_built between 1850 and 2100) |
| `manager_user_id` | uuid | references public.users(id) on delete set null |
| `description` | text |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `units`

Apartments/homes inside a property.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `property_id` | uuid | not null references public.properties(id) on delete cascade |
| `unit_number` | text | not null |
| `floor` | int | not null default 0 |
| `bedrooms` | int | not null default 1 check (bedrooms between 0 and 10) |
| `bathrooms` | int | not null default 1 check (bathrooms between 1 and 10) |
| `area_sqm` | numeric(8,2) | not null default 50 |
| `monthly_rent` | numeric(10,2) | not null default 0 check (monthly_rent >= 0) |
| `status` | text | not null default 'Vacant' check (status in ('Vacant','Occupied','UnderMaintenance')) |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |
| *(table)* | | `unique (property_id, unit_number)` |

### `tenants`

Tenant profile (1:1 with a Tenant user).

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `user_id` | uuid | not null unique references public.users(id) on delete cascade |
| `emergency_contact_name` | text |  |
| `emergency_contact_phone` | text |  |
| `notes` | text |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `tenancies`

Lease records; a unit has many over time, at most one active.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `tenant_id` | uuid | not null references public.tenants(id) on delete cascade |
| `unit_id` | uuid | not null references public.units(id) on delete restrict |
| `start_date` | date | not null |
| `end_date` | date |  |
| `monthly_rent` | numeric(10,2) | not null |
| `deposit` | numeric(10,2) | not null default 0 |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |
| *(table)* | | `check (end_date is null or end_date >= start_date)` |

### `workers`

Maintenance worker / contractor profile (1:1 with a Worker user).

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `user_id` | uuid | not null unique references public.users(id) on delete cascade |
| `company_name` | text |  |
| `specialisations` | text[] | not null default '{}' |
| `availability` | text | not null default 'Available' check (availability in ('Available','Busy','OffDuty')) |
| `hourly_rate` | numeric(8,2) |  |
| `rating` | double precision | not null default 5 |
| `max_concurrent_jobs` | int | not null default 5 check (max_concurrent_jobs between 1 and 20) |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `maintenance_requests`

Repair requests — the workflow aggregate.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `reference_number` | text | not null unique default ('RC-' \|\| nextval('public.request_reference_seq')) |
| `title` | text | not null check (char_length(title) between 5 and 90) |
| `description` | text | not null check (char_length(description) between 15 and 2000) |
| `category` | text | not null check (category in ('Plumbing','Electrical','AirConditioning','Heating','Appliances','StructuralDamage','Cleaning','PestControl','Other')) |
| `priority` | text | not null default 'Medium' check (priority in ('Low','Medium','High','Emergency')) |
| `status` | text | not null default 'Submitted' check (status in ('Submitted','UnderReview','Assigned','Accepted','InProgress','Completed','Approved','Rejected','Reopened')) |
| `property_id` | uuid | not null references public.properties(id) on delete restrict |
| `unit_id` | uuid | not null references public.units(id) on delete restrict |
| `tenant_id` | uuid | not null references public.tenants(id) on delete restrict |
| `preferred_visit_date` | date |  |
| `preferred_time_window` | text |  |
| `access_instructions` | text |  |
| `permission_to_enter` | boolean | not null default false |
| `resolved_at` | timestamptz |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `request_status_history`

Every status transition (drives timelines, SLA and audit).

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `maintenance_request_id` | uuid | not null references public.maintenance_requests(id) on delete cascade |
| `from_status` | text |  |
| `to_status` | text | not null |
| `changed_by_user_id` | uuid | not null references public.users(id) |
| `note` | text |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `request_notes`

Comments; internal notes are visible to staff only.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `maintenance_request_id` | uuid | not null references public.maintenance_requests(id) on delete cascade |
| `author_user_id` | uuid | not null references public.users(id) |
| `body` | text | not null check (char_length(body) between 2 and 2000) |
| `is_internal` | boolean | not null default true |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `work_orders`

Assignment of a request to a worker (one active per request).

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `maintenance_request_id` | uuid | not null references public.maintenance_requests(id) on delete cascade |
| `worker_id` | uuid | not null references public.workers(id) on delete restrict |
| `status` | text | not null default 'Pending' check (status in ('Pending','Accepted','Declined','InProgress','Completed','Closed','Cancelled')) |
| `scheduled_for` | timestamptz |  |
| `accepted_at` | timestamptz |  |
| `started_at` | timestamptz |  |
| `completed_at` | timestamptz |  |
| `estimated_hours` | numeric(5,2) |  |
| `actual_hours` | numeric(5,2) |  |
| `manager_instructions` | text |  |
| `completion_summary` | text |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `request_attachments`

Issue / before / after photos stored in Supabase Storage.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `maintenance_request_id` | uuid | not null references public.maintenance_requests(id) on delete cascade |
| `work_order_id` | uuid | references public.work_orders(id) on delete set null |
| `kind` | text | not null check (kind in ('IssuePhoto','BeforePhoto','AfterPhoto','Document')) |
| `file_name` | text | not null |
| `content_type` | text | not null |
| `size_bytes` | bigint | not null check (size_bytes between 1 and 10485760) |
| `storage_path` | text | not null, — path in bucket 'maintenance-photos' |
| `uploaded_by_user_id` | uuid | not null references public.users(id) |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `work_updates`

Progress updates posted on a work order.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `work_order_id` | uuid | not null references public.work_orders(id) on delete cascade |
| `author_user_id` | uuid | not null references public.users(id) |
| `type` | text | not null check (type in ('StatusChange','Note','Photo','Schedule')) |
| `message` | text | not null |
| `new_status` | text |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `notifications`

In-app notifications per user.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `user_id` | uuid | not null references public.users(id) on delete cascade |
| `type` | text | not null check (type in ('RequestSubmitted','WorkerAssigned','StatusChanged','RepairCompleted','RequestApproved','RequestReopened','Announcement','System')) |
| `title` | text | not null |
| `message` | text | not null |
| `maintenance_request_id` | uuid | references public.maintenance_requests(id) on delete cascade |
| `is_read` | boolean | not null default false |
| `read_at` | timestamptz |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `property_notices`

Announcements (property-specific or global).

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `property_id` | uuid | references public.properties(id) on delete cascade, — null = all properties |
| `title` | text | not null check (char_length(title) between 4 and 120) |
| `body` | text | not null |
| `category` | text | not null default 'General' check (category in ('General','Maintenance','Safety','Event')) |
| `is_pinned` | boolean | not null default false |
| `published_at` | timestamptz | not null default now() |
| `expires_at` | timestamptz |  |
| `author_user_id` | uuid | not null references public.users(id) |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `documents`

Leases, policies, manuals; approved ones feed the AI assistant.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `property_id` | uuid | references public.properties(id) on delete set null |
| `unit_id` | uuid | references public.units(id) on delete set null |
| `tenant_id` | uuid | references public.tenants(id) on delete set null |
| `title` | text | not null |
| `category` | text | not null check (category in ('Lease','Policy','Manual','Inspection','Invoice','Other')) |
| `visibility` | text | not null default 'ManagersOnly' check (visibility in ('ManagersOnly','Tenants','Workers','Everyone')) |
| `file_name` | text | not null |
| `content_type` | text | not null |
| `size_bytes` | bigint | not null check (size_bytes <= 26214400) |
| `storage_path` | text | not null, — path in bucket 'documents' |
| `is_knowledge_source` | boolean | not null default false |
| `extracted_text` | text |  |
| `uploaded_by_user_id` | uuid | not null references public.users(id) |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

### `document_chunks`

RAG chunks with pgvector embeddings.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `document_id` | uuid | not null references public.documents(id) on delete cascade |
| `chunk_index` | int | not null |
| `content` | text | not null |
| `embedding` | vector(1536) |  |
| `created_at` | timestamptz | not null default now() |
| *(table)* | | `unique (document_id, chunk_index)` |

### `audit_logs`

Who did what, when.

| Column | Type | Constraints / notes |
|---|---|---|
| `id` | uuid | primary key default gen_random_uuid() |
| `user_id` | uuid | references public.users(id) on delete set null |
| `action` | text | not null |
| `entity_type` | text | not null |
| `entity_id` | uuid |  |
| `details` | text |  |
| `ip_address` | text |  |
| `created_at` | timestamptz | not null default now() |
| `updated_at` | timestamptz |  |

## Indexes

```sql
create unique index if not exists ux_work_orders_one_active
    on public.work_orders(maintenance_request_id) where status in ('Pending','Accepted','InProgress');
create index if not exists ix_units_property            on public.units(property_id);
create index if not exists ix_tenancies_unit_start      on public.tenancies(unit_id, start_date desc);
create index if not exists ix_tenancies_tenant          on public.tenancies(tenant_id);
create index if not exists ix_requests_status_priority  on public.maintenance_requests(status, priority);
create index if not exists ix_requests_property         on public.maintenance_requests(property_id);
create index if not exists ix_requests_tenant           on public.maintenance_requests(tenant_id);
create index if not exists ix_requests_created          on public.maintenance_requests(created_at desc);
create index if not exists ix_history_request           on public.request_status_history(maintenance_request_id, created_at);
create index if not exists ix_notes_request             on public.request_notes(maintenance_request_id);
create index if not exists ix_attachments_request       on public.request_attachments(maintenance_request_id);
create index if not exists ix_work_orders_worker_status on public.work_orders(worker_id, status);
create index if not exists ix_work_orders_scheduled     on public.work_orders(scheduled_for) where scheduled_for is not null;
create index if not exists ix_work_updates_order        on public.work_updates(work_order_id, created_at desc);
create index if not exists ix_notifications_user        on public.notifications(user_id, is_read, created_at desc);
create index if not exists ix_notices_property          on public.property_notices(property_id, published_at desc);
create index if not exists ix_documents_knowledge       on public.documents(is_knowledge_source) where is_knowledge_source;
create index if not exists ix_audit_entity              on public.audit_logs(entity_type, entity_id);
create index if not exists ix_chunks_embedding          on public.document_chunks using hnsw (embedding vector_cosine_ops);
```

## Row Level Security summary

| Table | Tenant | Worker | Manager/Admin |
|---|---|---|---|
| properties, units | own property (via active tenancy) | — | all |
| maintenance_requests | own (select, insert as Submitted) | requests with own work order | all |
| request_notes | non-internal of visible requests; insert non-internal | same | all incl. internal |
| work_orders | of own requests | own (select/update) | all |
| notifications | own | own | own |
| property_notices | own property + global | — | all |
| documents | visibility Tenants/Everyone, own property/tenancy | Workers/Everyone | all |
| storage `maintenance-photos` | path `requests/{visible request id}/…` | same | same |

Helper functions: `app_role()`, `is_staff()`, `my_tenant_id()`, `my_worker_id()`, `my_property_ids()` (all `security definer`). The API uses the **service role** and enforces the same rules in code.

## Storage buckets

| Bucket | Limit | Types | Path convention |
|---|---|---|---|
| `maintenance-photos` | 10 MB | jpeg, png, webp, heic | `requests/{requestId}/{fileId}.jpg`, `workorders/{workOrderId}/…` |
| `documents` | 25 MB | pdf, txt, docx, png, jpg | `documents/{documentId}.{ext}` |
| `avatars` | 2 MB | jpeg, png, webp | `{userId}/avatar.jpg` |
