# Enterprise platform

Ready-made parts for building portals: shared .NET services, an Angular component library, and a template that joins them into a working portal.

| Folder | What it is |
|---|---|
| `dotnet/services` | Four shared services: approvals, notifications, files, audit |
| `dotnet/libs` | NuGet packages every .NET portal uses: sign-in, errors, database, outbox, Excel export, service clients |
| `angular/projects/ui-kit` | `@platform/ui-kit`: page frame, table, form, upload, approvals, notifications, dashboard, Arabic/English |
| `templates/portal` | A complete sample portal. It is also the template for new ones |
| `deploy` | Linux VM, Windows VM and OpenShift files, settings examples, database scripts |
| `scripts` | Local run, publish, database scripts, SonarQube |

## Try it (needs .NET 10 SDK and Node 22.22.3+)

    (cd angular && npm ci && npm run build)      # once
    scripts/dev.sh                               # services and portal API, using SQLite
    cd templates/portal/web && npm install && npm start    # http://localhost:4200

Use the account menu to switch between an employee, a manager and a finance approver.

## Start a new portal

    dotnet pack dotnet/libs/Platform.ServiceKit -o <feed> && dotnet pack dotnet/libs/Platform.Clients -o <feed>
    dotnet new install templates/portal
    dotnet new platform-portal -n LeaveRequests

Publish the NuGet and npm packages to your internal registries so generated portals can restore them.
`--uiKit <path to .tgz>` uses a local copy of the component library instead.

## Look and feel

The maroon and gold theme is in `angular/projects/ui-kit/styles.css`. Change the `--pk-*` values there to change every portal, or in one
portal's `web/src/styles.css` to change only that one.

- **Layout:** `Web:Layout` in the portal settings. `top` is the maroon bar with the menu below it; `side` is the logo and greeting in the menu with a white search bar.
- **Logo:** none is included. Put the official files in the portal's `web/public/brand` and set `logo` (white backgrounds) and `logoOnBrand` (maroon bar) on `<pk-shell>`.
- **Table:** search, dropdown filters, date range, advanced search, export and row actions are all settings on `<pk-data-table>`. See `web/src/app/requests/list.page.ts`.
- **Home cards:** `<pk-category-cards>`. See `web/src/app/home.page.ts`.

## How it fits together

- The browser talks only to the portal. The portal serves the Angular files and forwards `/platform/...` to the shared services, so no nginx or IIS is needed.
- Portals send approvals, notifications and audit events through an **outbox**: saved with the business data, delivered in the background, retried if a service is down.
- Portals ask the approvals service for results every 5 seconds. There is no message broker to run.
- Each service has its own database schema, on Oracle (19 or later) or SQL Server, chosen in settings.
- Java and Node applications can use the same services over REST. In development each service publishes its description at `/openapi/v1.json`.

See [docs/deployment.md](docs/deployment.md) and [docs/entra.md](docs/entra.md).

## Tests

    dotnet test dotnet/tests/Platform.Tests
    TEST_DB=SqlServer TEST_DB_ADMIN='<admin connection string>' dotnet test dotnet/tests/Platform.Tests
    TEST_DB=Oracle    TEST_DB_ADMIN='<admin connection string>' dotnet test dotnet/tests/Platform.Tests

The last two create throwaway databases or users named `T<id>_...` and do not remove them. Use a test server.
