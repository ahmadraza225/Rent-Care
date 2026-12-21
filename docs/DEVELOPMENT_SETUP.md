# Development setup

## Prerequisites

| Tool | Version used | Needed for |
|---|---|---|
| .NET SDK | 10.0.401 | everything |
| MAUI workload | `maui-windows` 10.0.110 | `RentCare.Mobile` on Windows |
| `maui` workload + Android SDK / Xcode | — | Android / iOS builds (not done on the build machine) |
| Docker Desktop | 27.x | container builds (optional) |
| Python 3.12+ & Playwright | optional | regenerating screenshots / diagrams / report |

```powershell
dotnet workload install maui-windows      # Windows MAUI target
dotnet workload install maui              # optional: Android/iOS (+ Android SDK via Visual Studio)
```

## Build & test

```powershell
dotnet restore RentCare.sln
dotnet build RentCare.sln      # all 11 projects (MAUI builds the Windows target)
dotnet test                    # 57 xUnit tests
```
No MAUI workload? Build without the mobile host: `dotnet build src/RentCare.Web` / `src/RentCare.Api` / `tests/RentCare.Tests`.

## Run

| App | Command | URL |
|---|---|---|
| Web dashboard (managers) | `dotnet run --project src/RentCare.Web --launch-profile http` | http://localhost:5200 |
| Mobile UI in the browser | `dotnet run --project src/RentCare.Mobile.Preview --launch-profile http` | http://localhost:5210 (use a phone-sized window) |
| MAUI app (Windows) | `dotnet run --project src/RentCare.Mobile -f net10.0-windows10.0.19041.0` | native window |
| API | `dotnet run --project src/RentCare.Api --launch-profile http` | http://localhost:5180/health · `/openapi/v1.json` |

Demo accounts (password **`Demo@123`**): `sarah.mitchell@rentcare.demo` (manager), `emma.clarke@rentcare.demo` (tenant), `james.carter@rentcare.demo` (worker). Registration invite codes: `WELCOME24` (tenant), `CREW2026` (worker).

### Shared data across apps (Api mode)
1. Start the API (above).
2. In `src/RentCare.Web/wwwroot/appsettings.json` and `src/RentCare.Mobile.Preview/wwwroot/appsettings.json` set `"DataMode": "Api"` and `"ApiBaseUrl": "http://localhost:5180/"`.
3. Run both clients. A tenant report from the mobile preview now appears live (SignalR) in the manager dashboard.

### Android emulator
Set `MauiProgram.ClientOptions.ApiBaseUrl = "http://10.0.2.2:5180/"` and allow cleartext for development, then `dotnet build src/RentCare.Mobile -p:RentCareAllPlatforms=true -f net10.0-android`.

## Configuration & secrets
- Copy `.env.example` → `.env` for Docker; for local API runs use user-secrets:
  `dotnet user-secrets --project src/RentCare.Api set "Supabase:JwtSecret" "<value>"`
- Never commit `.env`, keys or connection strings (`.gitignore` blocks them).

## Docker
```powershell
copy .env.example .env
docker compose up --build             # web :8081, api :8080
docker compose --profile db up        # + local Postgres running database/schema.sql
```
The Dockerfiles have not been built on the original machine (Docker daemon not running) — treat the first build as a verification step.

## Regenerating documentation assets
```powershell
python -m pip install playwright; python -m playwright install chromium; npm install docx@9 image-size@1
# start the web (5200) and mobile preview (5210) apps first
python tools/capture_screenshots.py        # → RentCare_Documentation/Screenshots
python tools/render_diagrams.py            # → RentCare_Documentation/Diagrams
node tools/build_report.js                 # → RentCare_Documentation/RentCare_Project_Report.docx
```

## Ports
API 5180/7180 · Web 5200/7200 · Mobile preview 5210 · Docker: API 8080, Web 8081, Postgres 5432.
