# SamplePortal

Angular 22 web app (`web`) and .NET 10 API (`api`), on the shared platform services (approvals, files, notifications, audit).

| To change | Go to |
|---|---|
| A module's data, rules, endpoints | `api/<Modules>/Model.cs`, `<Module>Service.cs`, `Endpoints.cs` |
| A module's screens | `web/src/app/<modules>/models.ts` (fields, options), `list.page.ts`, `edit.page.ts`, `detail.page.ts` |
| Tables, indexes | `api/PortalDb.cs` |
| Menu, routes, text | `web/src/app/app.ts`, `app.routes.ts`, `text.ts` |

**New module:** use the `add-module` skill. Never write one by hand; `tools/add-module.mjs` copies and connects it.
**Check:** `node tools/check.mjs`. It prints only failures. Do not run the steps one by one or print full logs.

## Rules
- Use the `pk-` components from `@platform/ui-kit` before writing your own: `pk-data-table`, `pk-form`, `pk-file-upload`, `pk-stat`, `pk-bars`,
  `pk-status`, `pk-approval-timeline`, `pk-approval-actions`. Their inputs are in `web/node_modules/@platform/ui-kit/types`.
- Text goes in `text.ts` in English and Arabic; templates use `{{ 'key' | t }}`. CSS uses `inline-start/end`, never left/right.
- Read records through the service's `Visible()`, so people see only what they may.
- Call `db.SubmitApproval/Notify/Audit` before `SaveChangesAsync`.
- Must work on Oracle and SQL Server: no raw SQL, `[MaxLength]` on strings, dates in UTC.
- Expected refusals: `throw AppException.Invalid/Conflict/NotFound`.
- After changing an entity, delete `api/.data` (local test data only).
