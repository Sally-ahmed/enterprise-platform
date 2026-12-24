# Repository access with approval

An Azure pipeline gives a person **Read** or **Contribute** on one Azure Repos repository, or removes it. Nothing changes until you approve.

```mermaid
flowchart LR
  A[Someone runs the pipeline<br/>and fills in the form] --> B{You approve?}
  B -->|No, or no answer| C[Nothing changes]
  B -->|Yes| D["Person is added to the<br/>Read or Contribute group"]
```

**Works with** repositories in Azure DevOps Services (dev.azure.com). It does not manage GitHub repositories or an on-premises Azure DevOps Server.

## Why it cannot be bypassed by editing the pipeline

The approval is a check on the **service connection**, which is the only thing holding the power to change access. Any pipeline, on any branch,
that tries to use it stops and waits for you. No password or token is stored.

People who are Project or Collection Administrators, or administrators of the service connection, can still change access or the checks directly. Keep those lists short.

## Set up once

You need to be a Project Collection Administrator, and able to create an app registration in Entra.

1. **Identity.** In Entra, create an app registration named `azure-devops-repo-access`. Give it no secret and no API permissions.
2. **Let it in.** Azure DevOps > Organization settings > Users > Add users: add it by name with **Basic** access.
3. **Let it manage access.** In each project it should manage: Project settings > Permissions > Project Administrators > add it.
4. **Service connection.** In the project that will hold the pipeline: Project settings > Service connections > New > **Azure DevOps**, with workload
   identity federation. Name it `repo-access`. Copy the **Issuer** and **Subject** it shows into the app registration (Certificates & secrets >
   Federated credentials > Other issuer), then save. Do **not** tick "Grant access permission to all pipelines".
5. **Your approval.** Open the service connection > ⋮ > Approvals and checks, and add:
   - **Approvals**: yourself, and a deputy for holidays. Turn off approving your own runs if a second person must always look.
   - **Branch control**: `refs/heads/main`, and require branch protection.
   - **Exclusive Lock**: so requests are handled one at a time.
6. **Pipeline.** List your repositories as `Project/Repository` in `pipelines/repo-access/azure-pipelines.yml`. Then Pipelines > New > choose this
   repository > Existing YAML file. Name it "Repository access". On the first run, permit it to use the service connection.
7. **Protect the files.** Repos > Branches > `main` > Branch policies: add yourself as a required reviewer for `/pipelines/repo-access/*`.
8. **Choose who can ask.** On the pipeline > ⋮ > Manage security, give "Queue builds" only to the people who may request access.

**Check who already has access.** Members of a project's Contributors and Readers groups can normally reach **every** repository in it. For this
approval to mean something, take people out of those groups. The pipeline warns you when a person is also in another group.

## Use it

**To ask:** Pipelines > Repository access > Run pipeline. Choose the repository, the person's e-mail, the access and the reason.

**To approve:** you get an e-mail. The stage name shows the full request, for example
*Grant Contribute on Payments/leave-requests to sara@... - joining the project*. Approve or reject it.

| | |
|---|---|
| Read | Clone and browse |
| Contribute | Also push, create branches and tags, and work on pull requests. Branch policies still apply |
| Change the level | Run Grant again with the new level; the old one is removed |
| Remove | Run Revoke. It also waits for approval |
| See who has access | Project settings > Permissions > the "Repo ..." groups |
| See who approved what | The pipeline's run history. Set its retention to match your audit rules |

## If it fails

| Message | Do this |
|---|---|
| "is not in this Azure DevOps organization" | Add the person under Organization settings > Users with a Basic licence, then run again |
| "No repository ..." | Check the spelling, and that step 3 was done for that project |
| "refused ... (403)" | The identity is not a Project Administrator there |
| "Could not sign in" | The issuer or subject in step 4 does not match |
