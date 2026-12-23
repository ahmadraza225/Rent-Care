-- =============================================================================
-- RentCare — PostgreSQL schema for Supabase
-- Matches RentCare.Infrastructure.Server/Persistence/RentCareDbContext (snake_case, enums stored as text).
-- RentCare.Api applies this file automatically (one transaction) when it first connects to an empty project.
-- It can also be run by hand in the Supabase SQL Editor on a NEW project; it is not meant to be run twice.
-- =============================================================================

create extension if not exists "pgcrypto";
create extension if not exists "vector";        -- optional, for RAG embeddings (document_chunks)

-- ───────────── Users (profile row per auth.users) ─────────────
create table if not exists public.users (
    id              uuid primary key references auth.users(id) on delete cascade,
    email           text not null unique,
    full_name       text not null check (char_length(full_name) between 1 and 80),
    phone           text,
    role            text not null default 'Tenant' check (role in ('Tenant','Worker','Manager','Admin')),
    avatar_url      text,
    is_active       boolean not null default true,
    last_login_at   timestamptz,
    created_at      timestamptz not null default now(),
    updated_at      timestamptz
);

-- ───────────── Portfolio ─────────────
create table if not exists public.properties (
    id               uuid primary key default gen_random_uuid(),
    name             text not null check (char_length(name) <= 100),
    code             text not null unique check (code ~ '^[A-Z]{2,5}$'),
    address_line     text not null,
    city             text not null,
    postal_code      text not null,
    type             text not null default 'ApartmentBuilding' check (type in ('ApartmentBuilding','Townhouse','MixedUse','StudentHousing')),
    year_built       int check (year_built between 1850 and 2100),
    manager_user_id  uuid references public.users(id) on delete set null,
    description      text,
    created_at       timestamptz not null default now(),
    updated_at       timestamptz
);

create table if not exists public.units (
    id             uuid primary key default gen_random_uuid(),
    property_id    uuid not null references public.properties(id) on delete cascade,
    unit_number    text not null,
    floor          int not null default 0,
    bedrooms       int not null default 1 check (bedrooms between 0 and 10),
    bathrooms      int not null default 1 check (bathrooms between 1 and 10),
    area_sqm       numeric(8,2) not null default 50,
    monthly_rent   numeric(10,2) not null default 0 check (monthly_rent >= 0),
    status         text not null default 'Vacant' check (status in ('Vacant','Occupied','UnderMaintenance')),
    created_at     timestamptz not null default now(),
    updated_at     timestamptz,
    unique (property_id, unit_number)
);

create table if not exists public.tenants (
    id                        uuid primary key default gen_random_uuid(),
    user_id                   uuid not null unique references public.users(id) on delete cascade,
    emergency_contact_name    text,
    emergency_contact_phone   text,
    notes                     text,
    created_at                timestamptz not null default now(),
    updated_at                timestamptz
);

-- One unit has many tenancies over time; at most one active (end_date null or in the future)
create table if not exists public.tenancies (
    id            uuid primary key default gen_random_uuid(),
    tenant_id     uuid not null references public.tenants(id) on delete cascade,
    unit_id       uuid not null references public.units(id) on delete restrict,
    start_date    date not null,
    end_date      date,
    monthly_rent  numeric(10,2) not null,
    deposit       numeric(10,2) not null default 0,
    created_at    timestamptz not null default now(),
    updated_at    timestamptz,
    check (end_date is null or end_date >= start_date)
);

create table if not exists public.workers (
    id                   uuid primary key default gen_random_uuid(),
    user_id              uuid not null unique references public.users(id) on delete cascade,
    company_name         text,
    specialisations      text[] not null default '{}',
    availability         text not null default 'Available' check (availability in ('Available','Busy','OffDuty')),
    hourly_rate          numeric(8,2),
    rating               double precision not null default 5,
    max_concurrent_jobs  int not null default 5 check (max_concurrent_jobs between 1 and 20),
    created_at           timestamptz not null default now(),
    updated_at           timestamptz
);

-- ───────────── Maintenance ─────────────
create sequence if not exists public.request_reference_seq start 1001;

create table if not exists public.maintenance_requests (
    id                     uuid primary key default gen_random_uuid(),
    reference_number       text not null unique default ('RC-' || nextval('public.request_reference_seq')),
    title                  text not null check (char_length(title) between 5 and 90),
    description            text not null check (char_length(description) between 15 and 2000),
    category               text not null check (category in ('Plumbing','Electrical','AirConditioning','Heating','Appliances','StructuralDamage','Cleaning','PestControl','Other')),
    priority               text not null default 'Medium' check (priority in ('Low','Medium','High','Emergency')),
    status                 text not null default 'Submitted' check (status in ('Submitted','UnderReview','Assigned','Accepted','InProgress','Completed','Approved','Rejected','Reopened')),
    property_id            uuid not null references public.properties(id) on delete restrict,
    unit_id                uuid not null references public.units(id) on delete restrict,
    tenant_id              uuid not null references public.tenants(id) on delete restrict,
    preferred_visit_date   date,
    preferred_time_window  text,
    access_instructions    text,
    permission_to_enter    boolean not null default false,
    resolved_at            timestamptz,
    created_at             timestamptz not null default now(),
    updated_at             timestamptz
);

create table if not exists public.request_status_history (
    id                      uuid primary key default gen_random_uuid(),
    maintenance_request_id  uuid not null references public.maintenance_requests(id) on delete cascade,
    from_status             text,
    to_status               text not null,
    changed_by_user_id      uuid not null references public.users(id),
    note                    text,
    created_at              timestamptz not null default now(),
    updated_at              timestamptz
);

create table if not exists public.request_notes (
    id                      uuid primary key default gen_random_uuid(),
    maintenance_request_id  uuid not null references public.maintenance_requests(id) on delete cascade,
    author_user_id          uuid not null references public.users(id),
    body                    text not null check (char_length(body) between 2 and 2000),
    is_internal             boolean not null default true,
    created_at              timestamptz not null default now(),
    updated_at              timestamptz
);

-- A request can have several work orders over time (reassignment); only one is active.
create table if not exists public.work_orders (
    id                      uuid primary key default gen_random_uuid(),
    maintenance_request_id  uuid not null references public.maintenance_requests(id) on delete cascade,
    worker_id               uuid not null references public.workers(id) on delete restrict,
    status                  text not null default 'Pending' check (status in ('Pending','Accepted','Declined','InProgress','Completed','Closed','Cancelled')),
    scheduled_for           timestamptz,
    accepted_at             timestamptz,
    started_at              timestamptz,
    completed_at            timestamptz,
    estimated_hours         numeric(5,2),
    actual_hours            numeric(5,2),
    manager_instructions    text,
    completion_summary      text,
    created_at              timestamptz not null default now(),
    updated_at              timestamptz
);
create unique index if not exists ux_work_orders_one_active
    on public.work_orders(maintenance_request_id) where status in ('Pending','Accepted','InProgress');

create table if not exists public.request_attachments (
    id                      uuid primary key default gen_random_uuid(),
    maintenance_request_id  uuid not null references public.maintenance_requests(id) on delete cascade,
    work_order_id           uuid references public.work_orders(id) on delete set null,
    kind                    text not null check (kind in ('IssuePhoto','BeforePhoto','AfterPhoto','Document')),
    file_name               text not null,
    content_type            text not null,
    size_bytes              bigint not null check (size_bytes between 1 and 10485760),
    storage_path            text not null,               -- path in bucket 'maintenance-photos'
    url                     text,                        -- inline image, only used by generated demo illustrations
    uploaded_by_user_id     uuid not null references public.users(id),
    created_at              timestamptz not null default now(),
    updated_at              timestamptz
);

create table if not exists public.work_updates (
    id              uuid primary key default gen_random_uuid(),
    work_order_id   uuid not null references public.work_orders(id) on delete cascade,
    author_user_id  uuid not null references public.users(id),
    type            text not null check (type in ('StatusChange','Note','Photo','Schedule')),
    message         text not null,
    new_status      text,
    created_at      timestamptz not null default now(),
    updated_at      timestamptz
);

-- ───────────── Communication ─────────────
create table if not exists public.notifications (
    id                      uuid primary key default gen_random_uuid(),
    user_id                 uuid not null references public.users(id) on delete cascade,
    type                    text not null check (type in ('RequestSubmitted','WorkerAssigned','StatusChanged','RepairCompleted','RequestApproved','RequestReopened','Announcement','System')),
    title                   text not null,
    message                 text not null,
    maintenance_request_id  uuid references public.maintenance_requests(id) on delete cascade,
    is_read                 boolean not null default false,
    read_at                 timestamptz,
    created_at              timestamptz not null default now(),
    updated_at              timestamptz
);

create table if not exists public.property_notices (
    id              uuid primary key default gen_random_uuid(),
    property_id     uuid references public.properties(id) on delete cascade,   -- null = all properties
    title           text not null check (char_length(title) between 4 and 120),
    body            text not null,
    category        text not null default 'General' check (category in ('General','Maintenance','Safety','Event')),
    is_pinned       boolean not null default false,
    published_at    timestamptz not null default now(),
    expires_at      timestamptz,
    author_user_id  uuid not null references public.users(id),
    created_at      timestamptz not null default now(),
    updated_at      timestamptz
);

create table if not exists public.documents (
    id                   uuid primary key default gen_random_uuid(),
    property_id          uuid references public.properties(id) on delete set null,
    unit_id              uuid references public.units(id) on delete set null,
    tenant_id            uuid references public.tenants(id) on delete set null,
    title                text not null,
    category             text not null check (category in ('Lease','Policy','Manual','Inspection','Invoice','Other')),
    visibility           text not null default 'ManagersOnly' check (visibility in ('ManagersOnly','Tenants','Workers','Everyone')),
    file_name            text not null,
    content_type         text not null,
    size_bytes           bigint not null check (size_bytes <= 26214400),
    storage_path         text not null,                  -- path in bucket 'documents'
    is_knowledge_source  boolean not null default false,
    extracted_text       text,
    uploaded_by_user_id  uuid not null references public.users(id),
    created_at           timestamptz not null default now(),
    updated_at           timestamptz
);

-- RAG: chunks + embeddings of approved knowledge documents (1536 dims = text-embedding-3-small)
create table if not exists public.document_chunks (
    id           uuid primary key default gen_random_uuid(),
    document_id  uuid not null references public.documents(id) on delete cascade,
    chunk_index  int not null,
    content      text not null,
    embedding    vector(1536),
    created_at   timestamptz not null default now(),
    unique (document_id, chunk_index)
);

-- Single-use registration codes. Tenant codes point at the unit the tenant will move into.
create table if not exists public.invite_codes (
    id           uuid primary key default gen_random_uuid(),
    code         text not null unique check (char_length(code) between 6 and 12),
    role         text not null constraint invite_codes_role_check check (role in ('Tenant','Worker','Manager')),
    unit_id      uuid references public.units(id) on delete cascade,
    used_at      timestamptz,
    created_at   timestamptz not null default now(),
    updated_at   timestamptz,
    check (role <> 'Tenant' or unit_id is not null)
);

create table if not exists public.audit_logs (
    id           uuid primary key default gen_random_uuid(),
    user_id      uuid references public.users(id) on delete set null,
    action       text not null,
    entity_type  text not null,
    entity_id    uuid,
    details      text,
    ip_address   text,
    created_at   timestamptz not null default now(),
    updated_at   timestamptz
);

-- ───────────── Indexes ─────────────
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

-- ───────────── Helper functions for RLS ─────────────
create or replace function public.app_role() returns text
    language sql stable security definer set search_path = public as
$$ select role from public.users where id = auth.uid() $$;

create or replace function public.is_staff() returns boolean
    language sql stable security definer set search_path = public as
$$ select coalesce((select role in ('Manager','Admin') from public.users where id = auth.uid()), false) $$;

create or replace function public.my_tenant_id() returns uuid
    language sql stable security definer set search_path = public as
$$ select id from public.tenants where user_id = auth.uid() $$;

create or replace function public.my_worker_id() returns uuid
    language sql stable security definer set search_path = public as
$$ select id from public.workers where user_id = auth.uid() $$;

-- Security definer so the work_orders policy does not read maintenance_requests through RLS (infinite recursion).
create or replace function public.is_my_request(request_id uuid) returns boolean
    language sql stable security definer set search_path = public as
$$ select exists (select 1 from public.maintenance_requests r where r.id = request_id and r.tenant_id = public.my_tenant_id()) $$;

create or replace function public.my_property_ids() returns setof uuid
    language sql stable security definer set search_path = public as
$$ select u.property_id from public.tenancies t join public.units u on u.id = t.unit_id
   where t.tenant_id = public.my_tenant_id() and (t.end_date is null or t.end_date >= current_date) $$;

-- Create a profile row automatically when someone signs up through Supabase Auth.
create or replace function public.handle_new_auth_user() returns trigger
    language plpgsql security definer set search_path = public as
$$
begin
    insert into public.users (id, email, full_name, role)
    values (new.id, new.email, coalesce(new.raw_user_meta_data->>'full_name', new.email), 'Tenant')
    on conflict (id) do nothing;
    return new;
end $$;

drop trigger if exists on_auth_user_created on auth.users;
create trigger on_auth_user_created after insert on auth.users
    for each row execute function public.handle_new_auth_user();

-- ───────────── Row Level Security ─────────────
-- RentCare.Api connects with the service role (bypasses RLS) and enforces business rules itself.
-- RLS protects any direct access with the anon/authenticated key (Supabase JS, Realtime, Storage).
alter table public.users                  enable row level security;
alter table public.properties             enable row level security;
alter table public.units                  enable row level security;
alter table public.tenants                enable row level security;
alter table public.tenancies              enable row level security;
alter table public.workers                enable row level security;
alter table public.maintenance_requests   enable row level security;
alter table public.request_status_history enable row level security;
alter table public.request_notes          enable row level security;
alter table public.request_attachments    enable row level security;
alter table public.work_orders            enable row level security;
alter table public.work_updates           enable row level security;
alter table public.notifications          enable row level security;
alter table public.property_notices       enable row level security;
alter table public.documents              enable row level security;
alter table public.document_chunks        enable row level security;
alter table public.audit_logs             enable row level security;
alter table public.invite_codes           enable row level security;   -- no policies: API only

-- users
create policy users_select on public.users for select using (id = auth.uid() or public.is_staff());
create policy users_update_self on public.users for update using (id = auth.uid()) with check (id = auth.uid() and role = public.app_role());
create policy users_staff_all on public.users for all using (public.is_staff()) with check (public.is_staff());

-- portfolio
create policy properties_read on public.properties for select using (public.is_staff() or id in (select public.my_property_ids()));
create policy properties_staff on public.properties for all using (public.is_staff()) with check (public.is_staff());
create policy units_read on public.units for select using (public.is_staff() or property_id in (select public.my_property_ids()));
create policy units_staff on public.units for all using (public.is_staff()) with check (public.is_staff());
create policy tenants_read on public.tenants for select using (public.is_staff() or user_id = auth.uid());
create policy tenants_staff on public.tenants for all using (public.is_staff()) with check (public.is_staff());
create policy tenancies_read on public.tenancies for select using (public.is_staff() or tenant_id = public.my_tenant_id());
create policy tenancies_staff on public.tenancies for all using (public.is_staff()) with check (public.is_staff());
create policy workers_read on public.workers for select using (public.is_staff() or user_id = auth.uid());
create policy workers_staff on public.workers for all using (public.is_staff()) with check (public.is_staff());

-- maintenance: tenants see their own; workers see requests they have (had) a work order for
create policy requests_read on public.maintenance_requests for select using (
    public.is_staff()
    or tenant_id = public.my_tenant_id()
    or exists (select 1 from public.work_orders w where w.maintenance_request_id = maintenance_requests.id and w.worker_id = public.my_worker_id()));
create policy requests_tenant_insert on public.maintenance_requests for insert
    with check (tenant_id = public.my_tenant_id() and status = 'Submitted');
create policy requests_staff on public.maintenance_requests for all using (public.is_staff()) with check (public.is_staff());

create policy history_read on public.request_status_history for select using (
    exists (select 1 from public.maintenance_requests r where r.id = maintenance_request_id));   -- inherits requests_read

create policy notes_read on public.request_notes for select using (
    public.is_staff() or (not is_internal and exists (select 1 from public.maintenance_requests r where r.id = maintenance_request_id)));
create policy notes_insert on public.request_notes for insert with check (
    author_user_id = auth.uid() and (public.is_staff() or not is_internal)
    and exists (select 1 from public.maintenance_requests r where r.id = maintenance_request_id));

create policy attachments_read on public.request_attachments for select using (
    exists (select 1 from public.maintenance_requests r where r.id = maintenance_request_id));
create policy attachments_insert on public.request_attachments for insert with check (
    uploaded_by_user_id = auth.uid() and exists (select 1 from public.maintenance_requests r where r.id = maintenance_request_id));

create policy work_orders_read on public.work_orders for select using (public.is_staff() or worker_id = public.my_worker_id()
    or public.is_my_request(maintenance_request_id));
create policy work_orders_worker_update on public.work_orders for update using (worker_id = public.my_worker_id()) with check (worker_id = public.my_worker_id());
create policy work_orders_staff on public.work_orders for all using (public.is_staff()) with check (public.is_staff());

create policy work_updates_read on public.work_updates for select using (
    exists (select 1 from public.work_orders w where w.id = work_order_id));
create policy work_updates_insert on public.work_updates for insert with check (
    author_user_id = auth.uid() and exists (select 1 from public.work_orders w where w.id = work_order_id and (w.worker_id = public.my_worker_id() or public.is_staff())));

-- communication
create policy notifications_own on public.notifications for select using (user_id = auth.uid());
create policy notifications_mark_read on public.notifications for update using (user_id = auth.uid()) with check (user_id = auth.uid());
create policy notices_read on public.property_notices for select using (
    public.is_staff() or property_id is null or property_id in (select public.my_property_ids()));
create policy notices_staff on public.property_notices for all using (public.is_staff()) with check (public.is_staff());

create policy documents_read on public.documents for select using (
    public.is_staff()
    or (public.app_role() = 'Tenant' and visibility in ('Tenants','Everyone')
        and (property_id is null or property_id in (select public.my_property_ids()))
        and (tenant_id is null or tenant_id = public.my_tenant_id()))
    or (public.app_role() = 'Worker' and visibility in ('Workers','Everyone')));
create policy documents_staff on public.documents for all using (public.is_staff()) with check (public.is_staff());
create policy chunks_staff on public.document_chunks for all using (public.is_staff()) with check (public.is_staff());
create policy audit_staff_read on public.audit_logs for select using (public.is_staff());

-- ───────────── Storage buckets (private) ─────────────
insert into storage.buckets (id, name, public, file_size_limit, allowed_mime_types) values
    ('maintenance-photos', 'maintenance-photos', false, 10485760, array['image/jpeg','image/png','image/webp','image/heic']),
    ('documents',          'documents',          false, 26214400, array['application/pdf','text/plain','application/vnd.openxmlformats-officedocument.wordprocessingml.document','image/png','image/jpeg']),
    ('avatars',            'avatars',            false, 2097152,  array['image/jpeg','image/png','image/webp'])
on conflict (id) do nothing;

-- Photos: path convention requests/{request_id}/{file}. Readers must be able to see the request.
create policy photos_read on storage.objects for select using (
    bucket_id = 'maintenance-photos' and exists (
        select 1 from public.maintenance_requests r where r.id::text = (storage.foldername(name))[2]));
create policy photos_insert on storage.objects for insert with check (
    bucket_id = 'maintenance-photos' and auth.role() = 'authenticated' and exists (
        select 1 from public.maintenance_requests r where r.id::text = (storage.foldername(name))[2]));
create policy documents_bucket_staff on storage.objects for all using (bucket_id = 'documents' and public.is_staff()) with check (bucket_id = 'documents' and public.is_staff());
create policy avatars_own on storage.objects for all using (bucket_id = 'avatars' and (storage.foldername(name))[1] = auth.uid()::text)
    with check (bucket_id = 'avatars' and (storage.foldername(name))[1] = auth.uid()::text);

-- ───────────── Realtime (optional; the app uses SignalR, Supabase Realtime is an alternative) ─────────────
-- alter publication supabase_realtime add table public.notifications;

-- ───────────── RAG similarity search ─────────────
create or replace function public.match_document_chunks(query_embedding vector(1536), match_count int, audience text)
returns table (document_id uuid, title text, content text, similarity double precision)
language sql stable as
$$
    select c.document_id, d.title, c.content, 1 - (c.embedding <=> query_embedding) as similarity
    from public.document_chunks c join public.documents d on d.id = c.document_id
    where d.is_knowledge_source
      and (audience in ('Manager','Admin')
           or (audience = 'Tenant' and d.visibility in ('Tenants','Everyone'))
           or (audience = 'Worker' and d.visibility in ('Workers','Everyone')))
    order by c.embedding <=> query_embedding
    limit match_count
$$;

-- ───────────── Data version ─────────────
-- The API keeps a read snapshot in memory and reloads it when this number changes, so edits made in the
-- Supabase dashboard show up too. The row also serialises writers (select … for update).
create table if not exists public.data_version (
    id       int primary key default 1 check (id = 1),
    version  bigint not null default 1
);
insert into public.data_version (id) values (1) on conflict do nothing;
alter table public.data_version enable row level security;   -- no policies: API only

create or replace function public.bump_data_version() returns trigger
    language plpgsql security definer set search_path = public as
$$
begin
    -- Nested changes (e.g. the profile row created by on_auth_user_created) must not wait for a writer's lock.
    if pg_trigger_depth() = 1 then
        update public.data_version set version = version + 1 where id = 1;
    end if;
    return null;
end $$;

do $$
declare t text;
begin
    foreach t in array array['users','properties','units','tenants','tenancies','workers','maintenance_requests','request_status_history',
        'request_notes','request_attachments','work_orders','work_updates','notifications','property_notices','documents','invite_codes']
    loop
        execute format('create trigger bump_version after insert or update or delete on public.%I for each statement execute function public.bump_data_version()', t);
    end loop;
end $$;
