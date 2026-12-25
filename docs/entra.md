# Entra ID set-up

Two kinds of app registration:

**1. "Platform services"** (one, shared by all four services)
- Expose an API: scope `access`. Set `requestedAccessTokenVersion` (or `accessTokenAcceptedVersion`) to `2` in the manifest.
- App role for **applications**: `Platform.Service`.
- App roles for **users**: `Platform.Admin`, `Platform.Auditor`, `Platform.Operator`, and one per approver group, such as `Approver.Manager` and `Approver.Finance`.
- The approvals service and the monitor call the other services, so give this registration its own secret and its own `Platform.Service` role.

**2. One per portal**
- Single-page application redirect URI: the portal's address with a trailing `/`.
- Expose an API: scope `access`, also with token version `2`.
- API permissions: *delegated* `access` and *application* `Platform.Service` on "Platform services", with admin consent.
- App roles for users: `Portal.Reader` (sees everyone's requests; give it to approvers), and `Platform.Operator` if this portal shows the service health page.
- A client secret for the portal API.

Approver roles belong on **Platform services**, not on the portal, because the approvals service is what checks them.

List each client id with a friendly name under `Platform:Applications` in every service's settings.
**Keep that name fixed**: it decides which portal owns a file or approval.
