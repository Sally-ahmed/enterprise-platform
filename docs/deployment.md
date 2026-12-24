# Deployment

## 1. Build once

`scripts/publish.sh linux-x64 win-x64` (or `publish.ps1` on Windows agents) writes one self-contained folder per service to `artifacts/`.
The .NET runtime is inside, so the VMs need neither .NET nor containers. Linux needs the ICU library (`dnf install libicu`).

## 2. Database

Give `deploy/database/<Oracle|SqlServer>/<service>.sql` to your DBA. Use a separate Oracle user or SQL Server database per service.
These scripts create a new database. Services never change tables outside development, so later versions need an ALTER script:
compare the output of `scripts/schema.sh` between versions.
For the audit account, grant only SELECT and INSERT on `AUDIT_EVENT`.

## 3. Settings

Copy `deploy/settings/<service>.json`, replace every `<...>` and protect the file: it holds passwords.
It lives outside the program folder, so upgrades do not touch it.

| Target | Settings file |
|---|---|
| Linux VM | `/etc/platform/<service>.json` |
| Windows VM | `C:\Platform\settings\<service>.json` (set `Files:Root` to `C:\\Platform\\data\\files`) |
| OpenShift | secret `<service>-settings`, key `settings.json`. Remove `Urls`; set `Files:Root` to `/data` |

**HTTPS on VMs:** replace `Urls` in the portal's settings with

    "Kestrel": { "Endpoints": { "Https": { "Url": "https://+:443", "Certificate": { "Path": "/etc/platform/portal.pfx", "Password": "..." } } } }

On Linux a port below 1024 also needs `AmbientCapabilities=CAP_NET_BIND_SERVICE` in the unit, or put your load balancer in front.
Allow only the portals and other services to reach ports 5101-5104.

## 4. Install

    sudo deploy/vm-linux/install.sh audit artifacts/linux-x64/audit 0.1.0
    sudo deploy/vm-linux/install.sh audit --rollback 0.1.0    # also applies new settings

    .\Install-PlatformService.ps1 -Name audit -Source .\win-x64\audit -Version 0.1.0
    .\Install-PlatformService.ps1 -Name audit -Version 0.1.0 -Rollback

OpenShift: build the image from the same folder with `deploy/openshift/Dockerfile`, then follow the comments at the top of `service.yaml`.

`/health/live` and `/health/ready` are open for load balancers. Several copies of any service can run together;
the files service then needs a shared folder.

## 5. SonarQube in the pipeline

Run `scripts/sonar.sh` with `SONAR_HOST_URL` and `SONAR_TOKEN` set. `SONAR_WAIT=true` fails the step when the quality gate fails.
The agent needs the .NET 10 SDK, Node and bash. The same C# rules run in every build, and `npm run lint` applies the TypeScript ones.
