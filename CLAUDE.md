# Enterprise platform

Shared .NET 10 services, Angular 22 component library and a portal template. Details are in `docs/`; open only the page you need.

| Path | Holds |
|---|---|
| `dotnet/services/<Name>Service` | Audit 5101, Files 5102, Notifications 5103, Approvals 5104, Monitor 5105 (no database, on purpose). `Program.cs` has the endpoints |
| `dotnet/libs/Platform.ServiceKit`, `Platform.Clients` | Shared code, and contracts between services |
| `dotnet/tests/Platform.Tests` | All backend tests |
| `angular/projects/ui-kit` | `@platform/ui-kit`. Text in `kit-text.ts`, colours in `styles.css` |
| `templates/portal` | Sample portal and `dotnet new` template, with its own `CLAUDE.md` |

**Check:** `node scripts/check.mjs`. It runs everything and prints only failures. Do not run the steps one by one or print full logs.

## Rules
- Must run on VMs without containers and on OpenShift. Nothing may need Docker at run time.
- Must work on Oracle 19 and SQL Server: no raw SQL, `[MaxLength]` on every string that is a key, indexed or sorted, and dates in UTC.
- SonarQube rules run in the build: 0 warnings.
- Call `db.SubmitApproval/Notify/Audit` before `SaveChangesAsync`, never the HTTP clients directly for writes.
- Every visible text exists in English and Arabic. CSS uses `inline-start/end`, never left/right.
- A changed entity needs `scripts/schema.sh` run again, and an ALTER script for databases already deployed.
- After changing ui-kit, portals see it only once it is rebuilt and reinstalled; `check.mjs` does both.
- Never put secrets in files; settings examples use `<PLACEHOLDER>`.
