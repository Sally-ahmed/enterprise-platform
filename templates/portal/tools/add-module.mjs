// Copies the sample "purchase requests" module under a new name and connects it: API, database, routes, menu and text.
//   node tools/add-module.mjs TravelRequest TR "Travel requests" "طلبات السفر"
import { cpSync, existsSync, readFileSync, readdirSync, renameSync, writeFileSync } from 'node:fs';
import { join } from 'node:path';

const [name, prefix, en, ar] = process.argv.slice(2);
if (!/^[A-Z][A-Za-z]+$/.test(name ?? '') || !/^[A-Z]{2,5}$/.test(prefix ?? '') || !en || !ar) {
  console.error('Usage: node tools/add-module.mjs <SingularName> <PREFIX> "<English menu name>" "<Arabic menu name>"');
  process.exit(1);
}
const root = join(import.meta.dirname, '..');
const plural = /[^aeiou]y$/.test(name) ? `${name.slice(0, -1)}ies` : `${name}s`;
const kebab = (s) => s.replace(/(?<=[a-z])(?=[A-Z])/g, '-').toLowerCase();
const key = name[0].toLowerCase() + name.slice(1);
const path = kebab(plural);
const from = { api: join(root, 'api/PurchaseRequests'), web: join(root, 'web/src/app/requests') };
const to = { api: join(root, 'api', plural), web: join(root, 'web/src/app', path) };
for (const dir of Object.values(from)) if (!existsSync(dir)) fail(`The sample module is missing: ${dir}`);
for (const dir of Object.values(to)) if (existsSync(dir)) fail(`Already there: ${dir}`);

const swaps = {
  api: [
    ['PurchaseRequests', plural], ['PurchaseRequest', name], ['RequestAttachment', `${name}Attachment`], ['db.Requests', `db.${plural}`],
    ['/requests/', `/${path}/`], ['purchase-requests', path], ['purchase-request', kebab(name)], ['Purchase requests', en], ['PR-', `${prefix}-`],
  ],
  web: [["'request.", `'${key}.`], ['/requests', `/${path}`], ['purchase-requests', path], ['app-request-', `app-${kebab(name)}-`]],
};
// Work out every edit first, so a changed file stops the script before anything is written.
const edits = [
  edit('api/Program.cs', [
    ['PurchaseRequests;\n', (l) => l.replace('PurchaseRequests', plural)],
    ['builder.Services.AddScoped<IApprovalTracker>(s => s.GetRequiredService<PurchaseRequestService>());\n',
      (l) => `builder.Services.AddScoped<${name}Service>();\n${l.replace('PurchaseRequest', name)}`],
    ['app.MapPurchaseRequests();\n', (l) => l.replace('PurchaseRequests', plural)],
  ]),
  edit('api/PortalDb.cs', [
    ['PurchaseRequests;\n', (l) => l.replace('PurchaseRequests', plural)],
    ['Set<PurchaseRequest>();\n', () => `    public DbSet<${name}> ${plural} => Set<${name}>();\n`],
    ['b.Entity<PurchaseRequest>().HasMany(x => x.Attachments).WithOne().HasForeignKey(x => x.PurchaseRequestId);\n', () =>
      ['.Ignore(x => x.Number).Ignore(x => x.IsEditable)', '.HasIndex(x => x.RequesterId)', '.HasIndex(x => x.Status)',
        `.HasMany(x => x.Attachments).WithOne().HasForeignKey(x => x.${name}Id)`].map((c) => `        b.Entity<${name}>()${c};\n`).join('')],
  ]),
  edit('web/src/app/app.routes.ts', [
    ["import('./requests/edit.page').then((m) => m.EditPage) },\n", () =>
      [['', 'list', 'ListPage'], ['/new', 'edit', 'EditPage'], ['/:id', 'detail', 'DetailPage'], ['/:id/edit', 'edit', 'EditPage']]
        .map(([p, file, page]) => `  { path: '${path}${p}', loadComponent: () => import('./${path}/${file}.page').then((m) => m.${page}) },\n`).join('')],
  ]),
  edit('web/src/app/app.ts', [["link: '/requests' },\n", () => `    { text: 'nav.${path}', icon: 'description', link: '/${path}' },\n`]]),
  edit('web/src/app/text.ts', [["  'request.change'", (l, all) => {
    const quote = (s) => `'${s.replaceAll('\\', '\\\\').replaceAll("'", "\\'")}'`;
    const own = all.split('\n').filter((x) => x.startsWith("  'request.")).map((x) => x.replace("'request.", `'${key}.`));
    return `${[`  'nav.${path}': { en: ${quote(en)}, ar: ${quote(ar)} },`, ...own].join('\n')}\n`;
  }]]),
];

for (const side of ['api', 'web']) {
  cpSync(from[side], to[side], { recursive: true });
  for (const file of readdirSync(to[side])) {
    const full = join(to[side], file);
    let text = readFileSync(full, 'utf8');
    for (const [a, b] of swaps[side]) text = text.replaceAll(a, b);
    writeFileSync(full, side === 'web' && file === 'list.page.ts' ? text.replace("'nav.requests'", `'nav.${path}'`) : text);
    if (file.includes('PurchaseRequest')) renameSync(full, join(to[side], file.replace('PurchaseRequest', name)));
  }
}
for (const { file, text } of edits) writeFileSync(file, text);

console.log(`Added api/${plural} and web/src/app/${path}.
Next: change the fields (Model.cs, ${name}Service.cs, Endpoints.cs, models.ts, list/edit/detail pages, '${key}.*' in text.ts),
add approval steps for "${kebab(name)}", delete api/.data so the local database is rebuilt, then run: node tools/check.mjs`);

/** After the last line containing each marker, inserts what the function returns. */
function edit(name_, inserts) {
  const file = join(root, name_);
  let text = readFileSync(file, 'utf8').replaceAll('\r\n', '\n');
  for (const [marker, make] of inserts) {
    const at = text.lastIndexOf(marker);
    if (at < 0) fail(`${name_} no longer contains: ${marker.trim()}`);
    const start = text.lastIndexOf('\n', at) + 1;
    const end = text.indexOf('\n', at) + 1;
    text = text.slice(0, end) + make(text.slice(start, end), text) + text.slice(end);
  }
  return { file, text };
}
function fail(message) {
  console.error(message);
  process.exit(1);
}
