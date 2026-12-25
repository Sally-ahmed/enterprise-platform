# Shared services

| Service | Port | Does |
|---|---|---|
| Audit | 5101 | Permanent record of who did what. No update or delete |
| Files | 5102 | Uploads: checks the type and content, scans for viruses, controls who can read |
| Notifications | 5103 | In-portal messages and e-mail, from texts in both languages |
| Approvals | 5104 | Approval steps, inbox and decisions |
| Monitor | 5105 | Watches every service and sends alerts. See [monitoring](monitoring.md) |

"App" below means a portal or service calling with its own token and the role `Platform.Service`. "User" is a signed-in person.

## Endpoints

| Call | Who | For |
|---|---|---|
| **Approvals** `POST /api/requests` | App | Submit. You choose the `id`; repeating it is harmless |
| `POST /api/requests/status-query` | App | Results for up to 200 ids |
| `GET /api/requests/{id}` | Portal that sent it, requester, approvers | Steps and decisions |
| `GET /api/inbox`, `/api/inbox/count` | User | Waiting for me |
| `POST /api/requests/{id}/decision` | User | `{ decision: Approve, Reject or Return, comment, version }` |
| `GET /api/definitions`, `PUT /api/definitions/{key}` | `Platform.Admin` | Approval steps |
| **Notifications** `POST /api/notifications` | App | Send to a `userId`, a `role` and/or an `email` |
| `GET /api/notifications/mine`, `/mine/unread-count`, `POST /mine/read` | User | The bell |
| `GET /api/templates`, `PUT /api/templates/{key}` | `Platform.Admin` | Texts, with `{{name}}` placeholders |
| **Files** `POST /api/files` | User | Upload one file (form field `file`) |
| `POST /api/files/{id}/link` | App | Claim it for a record. After that only this portal can read it |
| `GET /api/files/{id}/content` | Portal that claimed it, or the uploader | Download |
| `DELETE /api/files/{id}` | Uploader | Only before it is claimed |
| **Audit** `POST /api/audit-events` | App | Record an event |
| `GET /api/audit-events`, `/export` | `Platform.Auditor` | Search and Excel |

Files allows PDF, PNG, JPG, DOCX and XLSX, up to `Files:MaxMegabytes` (20). A file nobody claims is deleted after a day.
Errors come back as `application/problem+json` with a `title` for people and a `code` for programs.

## From a .NET portal

Call these **before** `SaveChangesAsync`. They are saved with your data and sent in the background, so nothing is lost if a service is down.

```csharp
db.SubmitApproval(new SubmitApproval(id, "travel-request", r.Number, r.Title, user.Person, link));
db.Notify("travel.booked", new() { ["title"] = r.Title }, userId: r.RequesterId, link: link);
db.Audit(user, "travel-request.updated", "TravelRequest", r.Number, new { r.Amount });
await db.SaveChangesAsync(ct);
```

`IApprovalTracker` brings results back into your records; register one for each kind of record. `CurrentUser` tells you who is calling.
Throw `AppException.NotFound()`, `.Invalid(code, message)` or `.Conflict(code, message)` for answers people should see.
`ExcelExport.File(...)` returns a workbook with headings in the user's language.

## From Java, Node or anything else

1. Get a token from Entra: client credentials, scope `api://<PLATFORM-CLIENT-ID>/.default`. Your app registration needs the role `Platform.Service`.
2. Add your client id to `Platform:Applications` in each service's settings.
3. Send JSON with `Authorization: Bearer <token>`.

```bash
curl -X POST http://<APPROVALS-HOST>:5104/api/requests -H "Authorization: Bearer $TOKEN" -H 'Content-Type: application/json' -d '{
  "id": "7d1f0c1e-2b0e-4b0e-9a53-0d5c7a0e1f11", "definitionKey": "travel-request", "reference": "TR-000001", "title": "Conference",
  "requester": { "id": "<ENTRA OBJECT ID>", "name": "Sara Hassan", "email": "sara@example.com" }, "link": "https://portal/travel/1" }'
```

Save your own record first and retry with the **same id** if the call fails. In development each service describes itself at `/openapi/v1.json`,
which can generate a Java or TypeScript client.
