# Getting started

You need the .NET 10 SDK, Node 22.22.3 or later, and Git. No database or containers: local runs use SQLite.

## Run the sample portal

    (cd angular && npm ci && npm run build)                 # once, builds the component library
    scripts/dev.sh                                          # all services and the portal API (Git Bash on Windows)
    cd templates/portal/web && npm install && npm start     # http://localhost:4200

The account menu switches between three people, so you can try the whole flow alone:

1. As **Sara (employee)**, create a request and submit it.
2. As **Omar (manager)**, open Approvals and approve it.
3. As **Laila (finance)**, approve it again. Sara's request is now Approved, and she has a notification.
4. As **Nour (operations)**, open Service health to see every service.

## Create a portal

    dotnet pack dotnet/libs/Platform.Clients -o <feed> && dotnet pack dotnet/libs/Platform.ServiceKit -o <feed>
    dotnet new install templates/portal
    dotnet new platform-portal -n LeaveRequests

`<feed>` is a folder or your internal NuGet feed. Add it to `nuget.config` in the new portal. Publish the component library to your internal
npm registry, or point at the file with `--uiKit file:<path to platform-ui-kit-0.1.0.tgz>`.

## Add a module

A module is one kind of record with its list, form, details page, approval, attachments, audit trail and Excel export.

    node tools/add-module.mjs TravelRequest TR "Travel requests" "طلبات السفر"

This copies the sample module and connects it. It works straight away; then change what makes it yours:

| Change | In |
|---|---|
| Fields and limits | `api/TravelRequests/Model.cs` |
| Filters, sorting, saving | `api/TravelRequests/TravelRequestService.cs` |
| Excel columns | `api/TravelRequests/Endpoints.cs` |
| Form, filters, statuses on screen | `web/src/app/travel-requests/models.ts`, `list.page.ts` |
| Details page | `web/src/app/travel-requests/detail.page.ts` |
| English and Arabic text | `travelRequest.*` in `web/src/app/text.ts` |

**Approval steps** live in the approvals service, under the key `travel-request`. Until they exist, submitted requests wait in the outbox.
Set them with `PUT /api/definitions/travel-request` (role `Platform.Admin`). Locally:

    TOKEN=$(echo -n '{"id":"admin","name":"Admin","email":null,"roles":["Platform.Admin"],"isApp":false}' | base64 -w0)
    curl -X PUT http://localhost:5104/api/definitions/travel-request -H "Authorization: Dev $TOKEN" -H 'Content-Type: application/json' \
      -d '{"steps":[{"nameEn":"Manager approval","nameAr":"اعتماد المدير","role":"Approver.Manager"}]}'

**After changing fields,** delete `api/.data` so the local database is rebuilt. Deployed databases need an ALTER script: see [deployment](deployment.md).

**Removing the sample:** do it last, because `add-module` copies from it. Delete `api/PurchaseRequests` and `web/src/app/requests`, then the lines
the build complains about. `home.page.ts` and `dashboard.page.ts` also use the sample; point them at your module.

## Before you push

    node tools/check.mjs        # in a portal
    node scripts/check.mjs      # in this repository
