import { spawnSync } from 'node:child_process';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

const root = fileURLToPath(new URL('..', import.meta.url));
const project = 'src/Cockpit.Web/Cockpit.Web.csproj';
const sdk = JSON.parse(readFileSync(new URL('../global.json', import.meta.url), 'utf8')).sdk.version;
function run(args) {
  const result = spawnSync('dotnet', args, { cwd: root, stdio: 'inherit' });
  if (result.error) throw result.error;
  if (result.status !== 0) throw Error(`dotnet ${args[0]} failed (${result.status}). Lockfiles are not verified.`);
}
const version = spawnSync('dotnet', ['--version'], { cwd: root, encoding: 'utf8' });
if (version.status !== 0 || version.stdout.trim() !== sdk) throw Error(`.NET SDK ${sdk} is required.`);

// Regenerate ordinary solution locks, including tests and project references.
run(['restore', 'Cockpit.slnx', '--force-evaluate']);
for (const runtime of ['win-x64', 'linux-x64', 'linux-arm64']) {
  const publish = ['publish', project, '-c', 'Release', '-r', runtime, '--self-contained', 'true',
    `-p:NuGetLockFilePath=packages.${runtime}.lock.json`, '-m:1', '-p:BuildInParallel=false'];
  // Publish has a different restore graph from `dotnet restore -r` on some hosts.
  // Generate from the exact packaging operation, then independently prove the lock.
  run([...publish, '-p:RestoreForceEvaluate=true']);
  run([...publish, '-p:RestoreLockedMode=true']);
}
run(['restore', 'Cockpit.slnx', '--locked-mode']);
console.log('Ordinary and all three runtime lockfiles regenerated and verified.');
