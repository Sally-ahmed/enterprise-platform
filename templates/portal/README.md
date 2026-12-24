# SamplePortal

Angular web app (`web`) and .NET API (`api`), using the shared platform services.

**Add a module** (list, form, details, approval, export) by copying the sample one:

    node tools/add-module.mjs TravelRequest TR "Travel requests" "طلبات السفر"

**Check everything** (build, lint, tests): `node tools/check.mjs`

With Claude Code, `/add-module` does the copy and then changes the fields, texts and approval steps for you.

| Do this | Where |
|---|---|
| The sample module. Remove it when you have your own | `web/src/app/requests`, `api/PurchaseRequests` |
| Menu, and which roles see each item | `web/src/app/app.ts` |
| English and Arabic text | `web/src/app/text.ts` |
| Brand colour | `web/src/styles.css` |
| Approval steps | `PUT /api/definitions/{key}` on the approvals service (role `Platform.Admin`) |

**Run locally:** start the shared services (`scripts/dev.sh` in the platform repository, which also starts its own sample portal
on port 5100: change `Urls` in one of the two), then `mkdir -p api/.data`, `dotnet run --project api` and `cd web && npm start`.

**Publish:**

    cd web && npm install && npm run build && cd ..
    dotnet publish api -c Release -r linux-x64 --self-contained -o out     # or win-x64
    cp -r web/dist/. out/wwwroot/

Deploy the `out` folder with the platform's VM or OpenShift scripts.
