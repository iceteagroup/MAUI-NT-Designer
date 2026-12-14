// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import { execFileSync } from 'node:child_process';
import { copyFileSync, cpSync, mkdirSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { expect, test, type Page } from '@playwright/test';
import { startServer, type RunningServer } from './server';

// Phase 15h: Edit Template > Edit Current on a control whose template is in App.xaml opens App.xaml's designer on
// the template (a new tab standalone), where its parts are edited on a preview control, as Visual Studio does.
// MAUI's Button has no template: the control is a ContentView with a ControlTemplate.
const VIEW = `<AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
        WidthRequest="600" HeightRequest="400">
    <ContentView x:Name="ok" AbsoluteLayout.LayoutBounds="20,20,100,30" ControlTemplate="{StaticResource AppRound}">
        <Label Text="OK"/>
    </ContentView>
</AbsoluteLayout>
`;

const APP = `<Application xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml">
    <Application.Resources>
        <ControlTemplate x:Key="AppRound">
            <Border x:Name="chrome" BackgroundColor="LightBlue" Stroke="Navy" StrokeThickness="1" StrokeShape="RoundRectangle 4">
                <ContentPresenter HorizontalOptions="Center" VerticalOptions="Center"/>
            </Border>
        </ControlTemplate>
    </Application.Resources>
</Application>
`;

const repo = resolve(dirname(fileURLToPath(import.meta.url)), '..', '..', '..');
const projectDir = join(repo, 'artifacts', 'test-projects', `e2e-template-${process.pid}`);
const project = join(projectDir, 'CustomControls.csproj');
const file = join(projectDir, 'Orders.xaml');
let server: RunningServer;

test.beforeAll(() => {
  rmSync(projectDir, { recursive: true, force: true });
  mkdirSync(projectDir, { recursive: true });
  cpSync(join(repo, 'samples', 'CustomControls'), projectDir, { recursive: true, filter: src => !/[\\/](bin|obj|artifacts)$/.test(src) });
  // Built against the MAUI-NT checkout as the sample is (as tests/MauiNT.Designer.Server.Tests/TestProjects.cs does).
  for (const name of ['Directory.Build.props', 'Directory.Build.targets', 'Directory.Packages.props']) {
    writeFileSync(join(projectDir, name), `<Project>\n  <Import Project="${join(repo, 'samples', name)}" />\n</Project>\n`);
  }
  copyFileSync(join(repo, 'samples', 'nuget.config'), join(projectDir, 'nuget.config'));
  writeFileSync(join(projectDir, 'App.xaml'), APP);
  execFileSync('dotnet', ['build', project, '-c', 'Debug', '-nologo', '-v:q'], { stdio: 'inherit' });
});

test.afterAll(() => {
  rmSync(projectDir, { recursive: true, force: true });
});

test.beforeEach(async ({ page }) => {
  test.setTimeout(120_000);
  writeFileSync(file, VIEW);
  server = await startServer(['--project', project, '--file', file]);
  await page.setViewportSize({ width: 1200, height: 800 });
  await page.goto(server.url);
  await expect(page.locator('#surface')).toHaveAttribute('data-frames', /^[1-9]/);
});

test.afterEach(async () => {
  await server?.stop();
});

const item = (page: Page, label: string) => page.locator('.context-menu-item', { has: page.locator('.context-menu-label', { hasText: new RegExp(`^${label}$`) }) });

test("Edit Current opens App.xaml's designer on the template", async ({ page, context }) => {
  const box = (await page.locator('#overlay').boundingBox())!;
  await page.mouse.click(box.x + 22, box.y + 22, { button: 'right' });
  await item(page, 'Edit Template').hover();
  const opened = context.waitForEvent('page');
  await item(page, 'Edit Current').click();
  const app = await opened;

  // The other designer shows App.xaml with the template entered on a preview button.
  await expect(app.locator('#scope-bar')).toBeVisible({ timeout: 30_000 });
  await expect(app.locator('#scope-control')).toHaveText('ControlTemplate');
  await expect(app.locator('#surface')).not.toHaveAttribute('data-selection', '');

  // The view that asked stays as it was.
  await expect(page.locator('#scope-bar')).toBeHidden();
  await app.close();
});
