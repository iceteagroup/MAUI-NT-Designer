// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import * as assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { findProject } from '../../src/projects';

// The project a view's designer server is started for: the nearest .csproj (MAUI has no Visual Basic).
describe('project lookup', () => {
  let root: string;

  beforeEach(() => {
    root = mkdtempSync(join(tmpdir(), 'mauint-vscode-project-'));
  });

  afterEach(() => {
    rmSync(root, { recursive: true, force: true });
  });

  function write(...segments: string[]): string {
    const file = join(root, ...segments);
    mkdirSync(join(file, '..'), { recursive: true });
    writeFileSync(file, '');
    return file;
  }

  it('finds the nearest .csproj above a view, the first by name in one folder', () => {
    const view = write('App', 'Views', 'MainPage.xaml');
    write('App', 'Views', 'MainPage.xaml.cs');
    const project = write('App', 'App.csproj');
    assert.equal(findProject(view), project);
    write('App', 'Views', 'Zed.csproj');
    const first = write('App', 'Views', 'Alpha.csproj');
    assert.equal(findProject(view), first);
    assert.equal(findProject(join(root, 'Loose.xaml')), undefined);
  });
});
