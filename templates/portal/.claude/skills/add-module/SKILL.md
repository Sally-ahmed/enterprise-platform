---
name: add-module
description: Adds a module (a kind of record with list, form, details, approval, export) to this portal. Use for any new kind of request or record.
---
Request: $ARGUMENTS

If fields or approval steps are missing, ask for all of them in one question. Otherwise do not ask.

1. Run `node tools/add-module.mjs <SingularName> <PREFIX> "<English>" "<Arabic>"`. Do not read the sample module or the script.
2. Change the copied files to the requested fields, API and web together. Read each file once, just before editing it:
   - `api/<Modules>/Model.cs`: entity, `RequestInput`, `RequestRow`, `RequestFilter`. Keep Id, FilesKey, Status, Requester*, CreatedAt, ApprovalId, Version.
   - `api/<Modules>/<Module>Service.cs`: `Search`, `SummaryAsync`, `SubmitAsync`, `ApplyAsync`, `ToRow`. Rules between fields: `throw AppException.Invalid(...)` in `ApplyAsync`.
   - `api/<Modules>/Endpoints.cs`: Excel columns.
   - `web/src/app/<modules>/models.ts` (`FIELDS`, options, types), `list.page.ts`, `edit.page.ts` (`value`), `detail.page.ts`.
   - `web/src/app/text.ts`: the `<module>.*` lines, English and Arabic. Remove those no longer used.
3. If `api/.data` exists, delete it: it holds only local test data.
4. Run `node tools/check.mjs` and fix what it reports.
5. Give the approval steps as the JSON body for `PUT /api/definitions/<module-key>` on the approvals service, and name any new `Approver.*` role to create in Entra.

Reply in at most 8 lines: what was added, the approval JSON, and anything left to do.
