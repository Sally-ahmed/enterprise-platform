// Builds, lints and tests this portal. Prints one line per step, and details only for what failed.
import { spawn } from 'node:child_process';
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

await Promise.all([run('api build', 'dotnet build -v quiet --nologo', 'api'), run('web lint', 'npm run lint', 'web'), run('web tests', 'npm test', 'web')]);
await run('web build', 'npm run build', 'web');
