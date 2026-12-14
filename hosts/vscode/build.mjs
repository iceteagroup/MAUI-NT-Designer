// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

// Bundles the extension into dist/ and copies the shared web client (shared/web-client/dist, built first with
// `npm run build` in shared/) into media/client, which the webviews load; with --with-server also the server.
import { build } from 'esbuild';
import { cpSync, existsSync, rmSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';

const here = dirname(fileURLToPath(import.meta.url));
const client = join(here, '..', '..', 'shared', 'web-client', 'dist');
if (!existsSync(join(client, 'main.js'))) {
  console.error(`The web client is not built (${client}). Run "npm ci && npm run build" in shared/ first.`);
  process.exit(1);
}

rmSync(join(here, 'media', 'client'), { recursive: true, force: true });
cpSync(client, join(here, 'media', 'client'), { recursive: true });

// --with-server: bundle the published server (eng/publish-server.sh, folder in MAUINT_SERVER_PUBLISH: a server for each
// framework, net10.0/ and net11.0/, each with its surface host and the web client) as server/, where the extension
// looks for it when no serverPath is configured and starts the one of the project's framework (src/projects.ts).
rmSync(join(here, 'server'), { recursive: true, force: true });
if (process.argv.includes('--with-server')) {
  const published = process.env.MAUINT_SERVER_PUBLISH;
  const frameworks = ['net10.0', 'net11.0'];
  const missing = published ? frameworks.filter(f => !existsSync(join(published, f, 'MauiNT.Designer.Server.dll')) || !existsSync(join(published, f, 'surface-host', 'MauiNT.Designer.SurfaceHost.dll'))) : frameworks;
  if (missing.length > 0) {
    console.error(`Set MAUINT_SERVER_PUBLISH to the folder eng/publish-server.sh wrote (no server for ${missing.join(', ')} there).`);
    process.exit(1);
  }
  cpSync(published, join(here, 'server'), { recursive: true });
}

await build({
  entryPoints: [join(here, 'src', 'extension.ts')],
  outfile: join(here, 'dist', 'extension.js'),
  bundle: true,
  platform: 'node',
  format: 'cjs',
  target: 'node20',
  sourcemap: 'linked',
  external: ['vscode', 'bufferutil', 'utf-8-validate'],
  logLevel: 'warning',
});

console.log('extension built in dist/, web client copied to media/client/');
