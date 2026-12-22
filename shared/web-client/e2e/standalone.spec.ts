// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { mkdtempSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { expect, test } from '@playwright/test';
import { startServer, type RunningServer } from './server';

let server: RunningServer;

test.beforeAll(async () => {
  server = await startServer();
});

test.afterAll(async () => {
  await server?.stop();
});

test('the startup line has the port and a 127.0.0.1 URL with a token', () => {
  const url = new URL(server.url);
  expect(url.hostname).toBe('127.0.0.1');
  expect(Number(url.port)).toBe(server.port);
  expect(url.searchParams.get('token')?.length).toBeGreaterThanOrEqual(32);
});

test('the client completes session/initialize', async ({ page }) => {
  await page.goto(server.url);
  const status = page.locator('#status');
  await expect(status).toHaveAttribute('data-state', 'initialized');
  await expect(status).toContainText('protocol 1');
  expect(await page.locator('body').getAttribute('data-session-id')).toMatch(/^[0-9a-f]{12}$/);

  // The token is removed from the address bar.
  expect(new URL(page.url()).search).toBe('');
});

test('a wrong token is refused', async ({ page }) => {
  const url = new URL(server.url);
  url.searchParams.set('token', 'wrong-token-wrong-token');
  await page.goto(url.toString());
  await expect(page.locator('#status')).toHaveAttribute('data-state', 'error');
  await expect(page.locator('#status')).toContainText('Could not connect');
});

test('a missing token is reported', async ({ page }) => {
  await page.goto(`http://127.0.0.1:${server.port}/`);
  await expect(page.locator('#status')).toHaveAttribute('data-state', 'error');
  await expect(page.locator('#status')).toContainText('No session token');
});

test('the page is served with a restrictive content security policy', async ({ request }) => {
  const response = await request.get(`http://127.0.0.1:${server.port}/`);
  expect(response.status()).toBe(200);
  expect(response.headers()['content-security-policy']).toContain("default-src 'self'");
});

// M6: the address loses the token once read; a reload finds the page's settings in the tab and takes its document over,
// unsaved edits, undo history and all, while the server keeps it (two minutes after the page's connection closed).
test('a reload takes the open document over with its unsaved edits and undo history', async ({ page }) => {
  const XAML = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
    <BoxView x:Name="box" AbsoluteLayout.LayoutBounds="20,20,80,40" Color="Orange"/>
</AbsoluteLayout>
`;
  const file = join(mkdtempSync(join(tmpdir(), 'designer-reload-')), 'View.xaml');
  writeFileSync(file, XAML);
  const own = await startServer(['--file', file]);
  try {
    await page.setViewportSize({ width: 1200, height: 700 });
    await page.goto(own.url);
    const body = page.locator('body');
    const surface = page.locator('#surface');
    await expect(surface).toHaveAttribute('data-frames', /^[1-9]/);
    // The toolbox, shown once it is filled, moves the surface: measure and click after that.
    await expect(body).toHaveAttribute('data-editing', 'true');
    const documentId = await body.getAttribute('data-document-id');
    const session = await body.getAttribute('data-session-id');
    const box = (await page.locator('#overlay').boundingBox())!;
    await page.mouse.click(box.x + 60, box.y + 40);
    await expect(surface).toHaveAttribute('data-selection', 'e1');
    await page.keyboard.press('ArrowRight');
    await expect(body).toHaveAttribute('data-dirty', 'true');

    await page.reload();
    await expect(page.locator('#status')).toHaveAttribute('data-state', 'initialized');
    await expect(surface).toHaveAttribute('data-frames', /^[1-9]/);
    expect(await body.getAttribute('data-session-id')).not.toBe(session);
    // The same document, not the file opened again: still unsaved, the file as it was.
    await expect(body).toHaveAttribute('data-document-id', documentId!);
    await expect(body).toHaveAttribute('data-dirty', 'true');
    expect(readFileSync(file, 'utf8')).toBe(XAML);
    // Nothing is selected in the new page; the moved box is where the edit put it.
    await expect(surface).not.toHaveAttribute('data-selection', /e/);
    await expect(body).toHaveAttribute('data-editing', 'true');
    await page.mouse.click(box.x + 61, box.y + 40);
    await expect(page.locator('#selection-info')).toHaveAttribute('data-bounds', '21 20 80 40');

    // The undo history came along: undo, redo, save.
    await page.keyboard.press('Control+Z');
    await expect(body).toHaveAttribute('data-dirty', 'false');
    await page.keyboard.press('Control+Y');
    await expect(body).toHaveAttribute('data-dirty', 'true');
    await page.keyboard.press('Control+S');
    await expect(body).toHaveAttribute('data-dirty', 'false');
    expect(readFileSync(file, 'utf8')).toContain('AbsoluteLayout.LayoutBounds="21,20,80,40"');
  } finally {
    await own.stop();
  }
});
