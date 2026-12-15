import { spawnSync } from 'node:child_process';
import { readFileSync, copyFileSync, cpSync, existsSync, mkdirSync, mkdtempSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const allowed = new Set(['win-x64', 'linux-x64', 'linux-arm64']);
const rid = process.argv[2];
const release = process.argv[3] === '--release';
if (!allowed.has(rid)) throw Error('Choose win-x64, linux-x64 or linux-arm64.');
const tool = (name) => process.platform === 'win32' && name === 'npm' ? 'npm.cmd' : name;
function run(exe, args, cwd = root) {
  const result = spawnSync(tool(exe), args, { cwd, stdio: 'inherit', shell: process.platform === 'win32' && exe === 'npm' });
  if (result.status !== 0) throw Error(`${exe} failed (${result.status ?? result.error?.message}).`);
}
const nodeMajor = Number(process.versions.node.split('.')[0]);
if (nodeMajor !== 24) throw Error('Node.js 24 is required.');
const version = spawnSync('dotnet', ['--version'], { cwd: root, encoding: 'utf8' });
if (version.status !== 0 || version.stdout.trim() !== '10.0.404') throw Error('.NET SDK 10.0.404 is required.');
const dir = mkdtempSync(join(tmpdir(), 'heat-pump-package-'));
const stage = join(dir, 'payload'); mkdirSync(stage);
run('npm', ['ci'], join(root, 'web'));
run('npm', ['run', 'build'], join(root, 'web'));
run('dotnet', ['publish', 'src/Cockpit.Web/Cockpit.Web.csproj', '-c', 'Release', '-r', rid, '--self-contained', 'true', '-o', join(stage, 'app'), '-p:RestoreLockedMode=true', `-p:NuGetLockFilePath=packages.${rid}.lock.json`, '-m:1', '-p:BuildInParallel=false']);
for (const privatePath of ['data', 'appsettings.Local.json']) {
  if (existsSync(join(stage, 'app', privatePath))) throw Error(`Local installation data must not enter packages: ${privatePath}`);
}
for (const notice of ['LICENSE', 'COPYRIGHT']) copyFileSync(join(root, notice), join(stage, 'app', notice));
copyFileSync(join(root, 'THIRD-PARTY-NOTICES.md'), join(stage, 'app', 'THIRD-PARTY-NOTICES.md'));
if (release) {
  run('node', ['tools/collect-third-party.mjs', join(stage, 'app')]);
} else {
  cpSync(join(root, 'third-party'), join(stage, 'app', 'third-party'), { recursive: true });
}
copyFileSync(join(root, 'installation', rid.startsWith('win-') ? 'install.ps1' : 'install.sh'), join(stage, rid.startsWith('win-') ? 'install.ps1' : 'install.sh'));
const serviceFiles = rid.startsWith('win-') ? ['install-service.ps1', 'WinSW-LICENSE.txt'] : ['install-service.sh'];
for (const file of serviceFiles) copyFileSync(join(root, 'installation', file), join(stage, file));
if (release) {
  const { version } = JSON.parse(readFileSync(join(root, 'web/package.json'), 'utf8'));
  copyFileSync(join(root, 'third-party', 'Waermewacht-LICENSE.txt'), join(stage, 'app', 'third-party', 'Waermewacht-LICENSE.txt'));
  const scripts = rid === 'win-x64' ? ['update-windows.ps1', 'ensure-python.ps1'] : [];
  for (const file of ['release_entry.py', 'update_installation.py', ...scripts]) {
    copyFileSync(join(root, 'installation', file), join(stage, file));
  }
  const platforms = rid === 'win-x64' ? ['windows.ps1'] : rid === 'linux-arm64' ? ['linux.sh', 'raspberry-pi.sh'] : ['linux.sh'];
  for (const platform of platforms) {
    copyFileSync(join(root, 'installation', 'bootstrap-' + platform), join(stage, 'app', 'update-' + platform));
  }
  const source = 'https://github.com/kretzp/heishamon-cockpit/tree/' + version;
  writeFileSync(join(stage, 'app', 'SOURCE.txt'), 'HeishaMon Cockpit ' + version + ' (MPL-2.0)\n' + source + '\n');
  writeFileSync(join(stage, 'PACKAGE-INFO.txt'), 'HeishaMon Cockpit\nTarget: ' + rid + '\nVersion: ' + version + '\nSource: ' + source + '\n');
} else writeFileSync(join(stage, 'PACKAGE-INFO.txt'), `HeishaMon Cockpit\nTarget: ${rid}\nLocal development package; not approved for public distribution.\n`);
const output = process.env.HPC_PACKAGE_OUTPUT ? resolve(process.env.HPC_PACKAGE_OUTPUT) : join(root, 'artifacts');
mkdirSync(output, { recursive: true });
const archive = join(output, `heishamon-cockpit-${rid}.tar.gz`);
if (existsSync(archive)) throw Error(`Package already exists: ${archive}. Move it before building again.`);
run('tar', ['-czf', archive, '-C', stage, '.']);
console.log(`Package: ${archive}`);
console.log(`Build staging retained for inspection: ${dir}`);
