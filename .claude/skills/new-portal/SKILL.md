---
name: new-portal
description: Creates a new portal from the template and checks that it builds.
---
Name (PascalCase) and optional folder: $ARGUMENTS. The default folder is next to this repository.

1. If the folder exists and is not empty, stop and say so.
2. From this repository, without reading the template:
   ```
   (cd angular && npm ci && npm run build)
   mkdir -p artifacts/nuget && for l in Clients ServiceKit; do dotnet pack dotnet/libs/Platform.$l -c Release -o artifacts/nuget -v quiet; done
   dotnet new install templates/portal --force
   dotnet new platform-portal -n <Name> -o <folder> --uiKit file:<repository>/angular/dist/platform-ui-kit-0.1.0.tgz
   ```
3. In the new folder, write `nuget.config` with `artifacts/nuget` (full path) as an extra package source. Skip this if the team has an internal feed.
4. Set `app.title` in `web/src/app/text.ts` in English and Arabic.
5. Run `(cd web && npm install)`, then `node tools/check.mjs`.

Reply in at most 5 lines, ending with: open the new folder and use `/add-module`.
