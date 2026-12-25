# UI components (`@platform/ui-kit`)

Every `text` input is a **key** in your `text.ts`, not the words themselves; that is how Arabic and English work. The sample portal in
`templates/portal/web/src/app` uses every component below.

## Set-up

```ts
providePlatform({ text: TEXT, devUsers: [...] })   // app.config.ts: sign-in, error messages, languages, icons
```

```css
@import '@platform/ui-kit/styles.css';             /* already in the template's angular.json */
```

## Components

| Component | For | Inputs (required in bold) | Output |
|---|---|---|---|
| `<pk-shell>` | Header, menu, language, notifications, account | **title**, **items** `NavItem[]`, layout, logo, logoOnBrand, pending, searchLink | |
| `<pk-data-table>` | Server-side table | **url**, **columns**, filters, advanced, actions, searchable, searchText, dateRange, exportUrl, initial | |
| `<pk-form>` | Form from a list of fields | **fields** `FormField[]`, value | submitted |
| `<pk-file-upload>` | Attachments | files (two-way), maxMegabytes | |
| `<pk-category-cards>` | Home page cards | **items** `Category[]`, selected | |
| `<pk-stat>` | Dashboard number | **label**, **value**, note (already translated) | |
| `<pk-bars>` | Bar chart | **items** `{label, value, text}[]` | |
| `<pk-status>` | Coloured label | **tone** `good, bad, wait, neutral`, **label** | |
| `<pk-approval-inbox>` | The approver's list, with Approve, Reject and Return | | |
| `<pk-approval-timeline>` | Steps and comments | **approval** | |
| `<pk-approval-actions>` | Decide on a details page. Hidden from people who cannot decide | **approvalId** | decided |
| `<pk-notification-bell>` | Already inside the shell | | |
| `<pk-service-health>` | Status of every service. See [monitoring](monitoring.md) | | |

## Table

```ts
columns: TableColumn<Row>[] = [
  { key: 'title', text: 'request.title', sortable: true, long: true, value: (r) => r.title },
  { key: 'amount', text: 'request.amount', numeric: true, value: (r, l) => l.number(r.amount) },
  { key: 'status', text: 'request.status', value: (r, l) => l.t(`status.${r.status}`), tone: (r) => TONES[r.status] },
];
actions: RowAction<Row>[] = [{ text: 'kit.view', icon: 'visibility', run: (r) => this.open(r) }];
```

- `long` stops after two lines. `link` turns the cell into a link. `tone` turns it into a coloured label.
- An action's `kind` can be `approve` (green), `reject` (red) or `menu` (under "…"). `show` hides it for some rows.
- Call `reload()` on the table after changing data elsewhere.

**What your API receives:** `page`, `pageSize`, `search`, `sort`, `desc`, one value for each filter and advanced field, and `from`/`to` with
`dateRange`. `from` is included and `to` is not. **It must return** `{ items, total, page, pageSize }`; `ToPagedAsync` in .NET does this.
`exportUrl` receives the same filters plus `lang`.

## Form

`type` is `text`, `textarea`, `number`, `date` or `select` (with `options`). Also `required`, `maxLength`, `min`, `hint` and `wide`.
Put the buttons inside the tag and call `form.submit()`; `submitted` fires only when every field is valid.
Disable the buttons while `upload.busy()` is true, or an attachment that is still uploading is left out.

## In your code

| Use | For |
|---|---|
| `{{ 'key' \| t }}`, `LanguageService.t/number/date` | Text, numbers and dates in the current language |
| `AuthService.me()`, `*pkHasRole="'Role'"`, `requireRole('Role')` | Who is signed in; hiding parts; protecting routes. The API must check too |
| `PendingApprovals.count` | Number waiting for this person, for the menu badge |
| `downloadFile(http, url)` | Downloads that need sign-in |
| `HANDLE_ERROR_LOCALLY` | Stop the automatic error message for one call |

## Colours

All are variables in `angular/projects/ui-kit/styles.css`: `--pk-brand`, `--pk-gold`, `--pk-page`, `--pk-good`, `--pk-bad`, `--pk-wait` and others.
Page classes: `pk-page`, `pk-page-head`, `pk-card`, `pk-actions`, `pk-muted`. Use `margin-inline-start`, never `margin-left`, so Arabic mirrors correctly.
