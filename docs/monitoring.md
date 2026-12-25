# Monitoring

Every service answers `/actuator/health`, in the same format as Spring Boot Actuator. The **Monitor** service asks all of them every 30 seconds,
shows the result on the **Service health** page of a portal, and sends an e-mail when something stops or starts working.

| Address | Shows | Who |
|---|---|---|
| `/health/live` | The program is running | Anyone. For OpenShift and load balancers |
| `/health/ready` | It can reach its database | Anyone. For OpenShift and load balancers |
| `/actuator/health` | Each part: database, outgoing messages, file storage, virus scanner, web app | Anyone sees up or down. Reasons need a role |
| `/actuator/info` | Version, start time, memory, CPU, threads, server name | Needs a role |

The roles are `Platform.Operator`, `Platform.Admin` and, for applications, `Platform.Service`.

| Status | Means |
|---|---|
| `UP` | Everything works |
| `DEGRADED` | It works, but needs attention: messages failing, disk nearly full, virus scanner unreachable |
| `DOWN` | It does not work, or does not answer |

## Set up the monitor

1. Copy `deploy/settings/monitor.json` and fill in the services, `AlertEmails` and the mail server.
2. Install it like the other services, with the name `monitor`. It needs **no database**, so it keeps working when the database is what failed.
   Run **one** copy, or every alert is sent twice.
3. In the portal's settings, set `Platform:Services:Monitor`. Give the people who may see the page the role `Platform.Operator`, on both "Platform services" and that portal.

On OpenShift use `REPLICAS=1`, and put `HistoryFile` on a volume, or remove it to keep history only until the next restart.
Put the monitor on a different VM from the services it watches, and let your existing monitoring or load balancer check the monitor's own `/health/live`.

## Add a service

Add it to `Monitor:Services` and restart the monitor.

```json
{ "Name": "Leave portal", "Url": "https://leave.example.com/actuator/health" }
```

`"SendToken": true` also gets the reasons and the version. Use it only for the shared services in this repository, because it sends them the monitor's own token.

| Service | Do this in it | `Url` |
|---|---|---|
| **.NET, from this platform** | Nothing | `.../actuator/health` |
| **.NET, any other** | See below | `.../health` |
| **Spring Boot** | Add `spring-boot-starter-actuator`. `management.endpoint.health.show-components=always` shows the parts | `.../actuator/health` |
| **Node** | A route that returns `{"status":"UP"}`, or status 503 when something is wrong | your route |
| **Angular, from this template** | Nothing: the portal checks that its Angular files are there | the portal's `/actuator/health` |
| **Angular, on nginx or IIS** | Nothing | the site's address |

Angular runs in the user's browser, so a check from outside can only tell whether the site is being served, not whether a page has an error.

**Any other .NET app** needs only what comes with ASP.NET Core. This is for .NET 6 or later; in .NET Core 3.1 the same calls go in `Startup.cs`:

```csharp
builder.Services.AddHealthChecks()
    .AddCheck("queue", () => QueueIsOpen() ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy());
app.MapHealthChecks("/health").AllowAnonymous();
```

On .NET 10 you can reference `Platform.ServiceKit` and call `app.MapActuator()` in place of the last line, to see each part separately.

## Add a check to your portal

```csharp
builder.Services.AddHealthChecks().AddCheck<CoreBankingCheck>("coreBanking", timeout: TimeSpan.FromSeconds(5));
```

It appears on the page by itself. Return `Degraded` when the portal can still be used without it. For a proper name in both languages, add
`kit.health.part.coreBanking` to the portal's `text.ts`.

## Settings

| `Monitor:` | Default | |
|---|---|---|
| `IntervalSeconds` | 30 | Time between checks |
| `TimeoutSeconds` | 10 | No answer by then counts as down |
| `FailuresBeforeAlert` | 2 | Bad answers in a row before the status changes. Recovery counts at once |
| `HistoryFile` | none | Keeps history and uptime across restarts |
| `AlertEmails` | none | Who is told. Changes found together go in one e-mail |
| `StatusPage` | none | Link in the e-mail |

Uptime counts only the time the monitor was running. A failed alert e-mail is sent again at the next check.
