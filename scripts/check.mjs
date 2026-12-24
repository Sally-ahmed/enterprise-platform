// Everything the pipeline checks, for people and for Claude. Prints one line per step, and details only for what failed.
import { spawn } from 'node:child_process';
import { rmSync } from 'node:fs';
import { join } from 'node:path';

const root = join(import.meta.dirname, '..');
const run = (name, command, dir) => new Promise((done) => {
  const p = spawn(command, { cwd: join(root, dir), shell: true, env: { ...process.env, NO_COLOR: '1', CI: '1' } });
  let out = '';
  p.stdout.on('data', (d) => (out += d));
  p.stderr.on('data', (d) => (out += d));
  p.on('close', (code) => {
    console.log(`${code === 0 ? 'ok  ' : 'FAIL'} ${name}`);
    if (code !== 0) {
      process.exitCode = 1;
      const lines = out.split('\n').filter((l) => l.trim());
      const errors = [...new Set(lines.filter((l) => /error|✗|×|FAIL|expected|received/i.test(l)))];
      console.log((errors.length ? errors : lines).slice(0, 30).map((l) => `     ${l.slice(0, 300)}`).join('\n'));
    }
    done();
  });
});

const web = 'templates/portal/web';
await Promise.all([
  run('services: build and tests', 'dotnet build -v quiet --nologo Platform.slnx && dotnet test tests/Platform.Tests --no-build', 'dotnet'),
  (async () => {
    await Promise.all([run('ui-kit lint', 'npm run lint', 'angular'), run('ui-kit tests', 'npm test', 'angular')]);
    await run('ui-kit build', 'npm run build', 'angular');
    // npm keeps the old copy of a local package unless it is removed first.
    for (const old of ['node_modules/@platform', 'package-lock.json']) rmSync(join(root, web, old), { recursive: true, force: true });
    await run('portal install', 'npm install --no-audit --no-fund', web);
    await Promise.all([run('portal lint', 'npm run lint', web), run('portal tests', 'npm test', web)]);
    await run('portal build', 'npm run build', web);
  })(),
]);
