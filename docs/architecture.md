# Architecture

```mermaid
flowchart LR
  B[Browser<br/>Angular + ui-kit] --> P[Portal<br/>.NET API, serves the web app]
  P -->|"own data"| PD[(Portal database)]
  P -->|"/platform/... and background sending"| S
  subgraph S[Shared services]
    A[Approvals]
    N[Notifications]
    F[Files]
    U[Audit]
  end
  A --> N
  A --> U
  S --> SD[(One database each)]
  N --> M[Mail server]
  F --> V[ClamAV + file folder]
```

## The rules it follows

| Rule | Why |
|---|---|
| The browser talks only to its portal, which forwards `/platform/<service>/api/...` | One address, no CORS, no nginx or IIS |
| Each service checks the user's token itself | A mistake in a portal cannot open someone else's approvals |
| Each portal and service owns its database | They can be deployed and upgraded separately |
| Programs are self-contained folders | The same build runs on VMs without containers and on OpenShift |
| Settings sit in one file outside the program folder | Upgrades never overwrite them |

## What happens when a request is submitted

1. The portal saves the new status **and** the message for the approvals service in one transaction. The message goes into the `OUTBOX_MESSAGE` table.
2. A background worker sends it, normally within 2 seconds. If the service is down it retries, waiting longer each time, up to 12 attempts.
3. Approvals creates the steps, notifies the approvers and writes to the audit trail.
4. An approver decides. The requester can never decide their own request, whatever roles they hold.
5. The portal asks approvals for results every 5 seconds and updates its record.

Messages can arrive twice, so every message has an id and the services ignore repeats. No message broker is needed.

## Sign-in

People sign in with Entra ID in the browser. Portals and services call each other with their own identity and the role `Platform.Service`.

| Role | Gives | Set on |
|---|---|---|
| `Portal.Reader` | See everyone's records in one portal | The portal |
| `Approver.*` | Decide steps that name this role | Platform services |
| `Platform.Admin` | Change approval steps and notification texts | Platform services |
| `Platform.Auditor` | Read and export the audit trail | Platform services |
| `Platform.Operator` | See the health of services | Platform services, and the portal that shows the page |
| `Platform.Service` | Applications only: call the services | Platform services |

`Auth:Mode=Dev`, the user switcher, works only when the environment is `Development`. Programs refuse to start with it anywhere else.

## Database

One model works on Oracle 19 or later and SQL Server. Names are `UPPER_SNAKE_CASE`, dates are UTC, and enums are stored as text.
Tables are created automatically only in development. Everywhere else your DBA runs the scripts from `scripts/schema.sh`.
