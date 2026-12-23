# Deployment: Supabase + Render

One free Render web service (built from the root `Dockerfile`) runs the API and serves both Blazor apps from the same address.

| Address | What |
|---|---|
| `/` | Manager dashboard |
| `/mobile/` | Tenant and worker app |
| `/api`, `/hubs/maintenance` | API and SignalR |
| `/health` | Health check (`dataMode` must be `Supabase`) |

## How Supabase is used

- **PostgreSQL** is the source of truth. The API applies `database/schema.sql` once, when it first connects to an empty project.
- **Auth** owns accounts and passwords. The API checks access tokens with the project's public signing keys and takes the role from `public.users`.
- **Storage** keeps photos and documents in private buckets. Clients get signed links that expire.
- Each write runs in one transaction and commits before the response is sent. Realtime events go out after the commit.
- Reads use an in-memory snapshot that is checked against `public.data_version` on every request, so edits made in the Supabase dashboard appear too. Every write loads the whole data set, which suits a small portfolio (thousands of rows, not millions).

## First deployment

1. Render → **New → Blueprint** → choose this repository. `render.yaml` fills in everything except two secrets.
2. Enter the secrets:
   - `Supabase__DbPassword`: the database password (only the password, not the connection string). Supabase → Project Settings → Database.
   - `Supabase__ServiceRoleKey`: Supabase → Project Settings → API Keys → secret key.
3. Deploy. On the first start the API creates the tables and adds the sample portfolio.
4. Supabase → Authentication → URL Configuration: set **Site URL** to the Render address and add `<address>/reset-password` to the redirect URLs.

Never commit either secret. They bypass Row Level Security.

## Sample sign-in accounts

Every sample account has the password `111111`. Everyone signs in on `/`; tenants and workers are taken to `/mobile/`.

| Role | Email |
|---|---|
| Manager | ahmedraza225@gmail.com |
| Manager | sarah.mitchell@rentcare.demo |
| Administrator | daniel.okafor@rentcare.demo |
| Tenant | usman@gmail.com |
| Tenant | emma.clarke@rentcare.demo |
| Worker | james.carter@rentcare.demo |

These passwords are public. Set `Supabase__SeedDemoData=false` before the first start for a real system.

People can also register on `/register`: tenants choose a vacant home, workers their trades, managers need an invitation code
(dashboard → Settings → Invitations). Email addresses are not verified.

## Limits

- Render's free service sleeps after 15 minutes without traffic; the next visit can take about a minute.
- Supabase's built-in email only delivers to members of the Supabase organisation. Password-reset emails for other people need custom SMTP (Supabase → Authentication → Emails).
- Overdue-request reminder emails are only logged. The AI assistant quotes approved documents unless an `AI__*` provider is configured.
