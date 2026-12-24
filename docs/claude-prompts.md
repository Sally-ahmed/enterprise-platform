# Building with Claude, using fewer tokens

Most tokens go on Claude reading files to find its way and rewriting code that already exists. This repository avoids both:

| Piece | Saves |
|---|---|
| `CLAUDE.md` in this repository and in every new portal | Claude reads one short page in place of searching the code |
| `add-module.mjs` | A script copies and connects a whole module; Claude only changes what is different |
| `check.mjs` | Build, lint and tests print one line per step, with details only for failures |
| The commands below | One line from you in place of a page of instructions |

## Commands (Claude Code)

| Type | Where | Does |
|---|---|---|
| `/new-portal LeaveRequests` | This repository | Creates and checks a new portal |
| `/add-module ...` | A portal | Adds a module: fields, screens, texts, approval steps |
| `/release 1.2.0` | This repository | Checks, builds the folders to deploy, and lists database changes |

For `/add-module`, give everything at once. Fill this in:

    /add-module TravelRequest, prefix TR, "Travel requests" / "طلبات السفر"
    Fields: title text 200; destination select Cairo, Dubai, London; from date; to date (after from); cost number; reason long text
    Filters: destination, status. Advanced: cost from/to
    Approval: manager (Approver.Manager), then HR (Approver.HR)
    Everyone sees their own; Portal.Reader sees all

## Prompts for other jobs

    Change: in travel-requests, make cost optional and hide it from the list. Only that module.

    Fix: on /travel-requests, filtering by Dubai also shows London. Expected: only Dubai. Add a test.

    Screen: a page "Upcoming trips" in the menu. A pk-data-table on GET /api/travel-requests/upcoming: approved, starting in the next 30 days.

    Look: change the brand colour to #004B6B for this portal only.

    Explain in 5 lines how an approval result gets back to the portal. Do not change anything.

## Habits that save the most

1. **One job per session.** Start again with `/clear` when you change subject. Everything earlier in a session is sent again with each message.
2. **Say where and what "done" means.** "In travel-requests, only the list page" saves a search of the whole portal.
3. **Send the details together.** One full message costs less than five corrections.
4. **Paste the error, not the log.** Ten lines around the message are enough.
5. **Send screenshots only for looks.** Describe behaviour in words.
6. **Use a smaller model for routine work** (`/model`): texts, fields and small fixes. Keep the largest for design and hard bugs.
7. **Keep `CLAUDE.md` short.** It is read in every session. Add a rule only after Claude gets the same thing wrong twice.

Not using Claude Code? Paste the portal's `CLAUDE.md` first, then one of the prompts above.
