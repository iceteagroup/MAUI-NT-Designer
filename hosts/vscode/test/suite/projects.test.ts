// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

import * as assert from 'node:assert/strict';
import { mkdirSync, mkdtempSync, rmSync, unlinkSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import * as vscode from 'vscode';
import {
  assetsFile, bundledServer, findProject, frameworksText, isDesignableFile, isMauiNtProject, isMauiNtProjectText, isMauiXaml, listsRuntime,
  serverFramework, targetFrameworks,
} from '../../src/projects';
import type { TestApi } from '../../src/extension';

// M7: the XAML files the extension offers the designer on, and the bundled server of a project's framework; the
// rules of hosts/common/MauiNtProjects.cs (MauiNtProjectsTests in tests/MauiNT.Designer.Server.Tests).
const maui = 'xmlns="http://schemas.microsoft.com/dotnet/2021/maui" xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"';
const wpf = 'xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"';

describe('MAUI NT projects', () => {
  let root: string;

  beforeEach(() => {
    root = mkdtempSync(join(tmpdir(), 'mauint-vscode-projects-'));
  });

  afterEach(() => {
    rmSync(root, { recursive: true, force: true });
  });

  function write(path: string, text: string): string {
    const file = join(root, path);
    mkdirSync(join(file, '..'), { recursive: true });
    writeFileSync(file, text);
    return file;
  }

  it('tells MAUI NT projects by their SDK, packages, props or restore, not by a comment, stock MAUI or WPF', () => {
    assert.ok(isMauiNtProjectText('<Project Sdk="MAUI-NT/0.1.0-preview.1"></Project>'));
    assert.ok(isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="MAUI-NT" Version="0.1.0" /></ItemGroup></Project>'));
    assert.ok(isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><UseMauiNt>true</UseMauiNt></PropertyGroup></Project>'));
    assert.ok(isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"><Import Project="$(MauiNtRoot)/samples/MauiNt.Sample.props" /></Project>'));
    assert.ok(isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"></Project>', '{"libraries":{"MAUI-NT/0.1.0":{}}}'));
    // The package id since the IceTeaGroup.* prefix (the old MAUI-NT above is still recognized).
    assert.ok(isMauiNtProjectText('<Project Sdk="IceTeaGroup.MAUI-NT/1.0.0-preview.1"></Project>'));
    assert.ok(isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="IceTeaGroup.MAUI-NT" Version="1.0.0" /></ItemGroup></Project>'));
    assert.ok(isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"></Project>', '{"libraries":{"IceTeaGroup.MAUI-NT/1.0.0":{}}}'));
    assert.ok(!isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>', '{"libraries":{"Microsoft.Maui.Controls/10.0.0":{}}}'));
    assert.ok(!isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"><ItemGroup><PackageReference Include="WpfNt" /></ItemGroup></Project>'));
    assert.ok(!isMauiNtProjectText('<Project Sdk="Microsoft.NET.Sdk"><!-- not MauiNt yet --></Project>'));
    assert.ok(!isMauiNtProjectText('<Project Sdk="MAUI-NT/0.1.0"><PropertyGroup><UseWPF>true</UseWPF></PropertyGroup></Project>'));
  });

  it('tells MAUI XAML by its root element\'s namespace', () => {
    assert.ok(isMauiXaml(`<ContentPage ${maui}/>`));
    assert.ok(isMauiXaml(`<?xml version="1.0"?>\n<!-- <Window xmlns="x"/> -->\n<Shell ${maui} Title="a > b"/>`));
    assert.ok(isMauiXaml('<m:ContentView xmlns:m="http://schemas.microsoft.com/dotnet/2021/maui" xmlns="urn:other"/>'));
    assert.ok(!isMauiXaml(`<Window ${wpf}/>`));
    assert.ok(!isMauiXaml(`<Page ${wpf} xmlns:m="http://schemas.microsoft.com/dotnet/2021/maui"/>`));
    assert.ok(!isMauiXaml('<ContentPage xmlns="http://xamarin.com/schemas/2014/forms"/>'));
    assert.ok(!isMauiXaml('not xaml'));
    // MAUI's global namespace, and MAUI's implicit xmlns (no default namespace declared).
    assert.ok(isMauiXaml('<ContentPage xmlns="http://schemas.microsoft.com/dotnet/maui/global"/>'));
    assert.ok(isMauiXaml('<ContentPage x:Class="App.Page"><Label/></ContentPage>'));
    assert.ok(!isMauiXaml('<m:ContentPage x:Class="App.Page"/>'));
  });

  it('offers the designer on MAUI XAML of a MAUI NT project or of no project', () => {
    assert.ok(isDesignableFile(write('loose/Page.xaml', `<ContentPage ${maui}/>`)));
    assert.ok(!isDesignableFile(write('loose/Window.xaml', `<Window ${wpf}/>`)));
    const project = write('nt/App.csproj', '<Project Sdk="MAUI-NT/0.1.0"></Project>');
    const page = write('nt/Views/Page.xaml', `<ContentPage ${maui}/>`);
    assert.equal(findProject(page), project);
    assert.ok(isDesignableFile(page));
    write('maui/App.csproj', '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>');
    assert.ok(!isDesignableFile(write('maui/Page.xaml', `<ContentPage ${maui}/>`)));
    assert.ok(!isDesignableFile(join(root, 'missing.xaml')));
  });

  it('chooses the server of the project\'s framework', () => {
    const all = (): boolean => true;
    const only10 = (m: number): boolean => m === 10;
    const none = (): boolean => false;
    assert.deepEqual(targetFrameworks('<Project Sdk="MAUI-NT/0.1.0"></Project>'), ['net10.0']);
    assert.deepEqual(targetFrameworks('<Project Sdk="IceTeaGroup.MAUI-NT/1.0.0"></Project>'), ['net10.0']);
    assert.equal(serverFramework('<Project Sdk="MAUI-NT/0.1.0"></Project>', all), 'net10.0');
    assert.equal(serverFramework('<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>', all), 'net10.0');
    assert.equal(serverFramework('<Project><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup></Project>', all), 'net10.0');
    assert.equal(serverFramework('<Project><PropertyGroup><TargetFrameworks>net10.0-android;net10.0</TargetFrameworks></PropertyGroup></Project>', all), 'net10.0');
    assert.equal(serverFramework('<Project><PropertyGroup><TargetFramework>net12.0</TargetFramework></PropertyGroup></Project>', all), 'net10.0');
    assert.equal(serverFramework(undefined, all), 'net10.0');
    // Only .NET 10 installed: the targeted framework that runs, else the installed one, never a server that cannot start.
    assert.equal(serverFramework('<Project Sdk="MAUI-NT/0.1.0"></Project>', only10), 'net10.0');
    assert.equal(serverFramework('<Project><PropertyGroup><TargetFrameworks>net10.0;net11.0</TargetFrameworks></PropertyGroup></Project>', only10), 'net10.0');
    assert.equal(serverFramework('<Project><PropertyGroup><TargetFramework>net12.0</TargetFramework></PropertyGroup></Project>', only10), 'net10.0');
    assert.equal(serverFramework('<Project><PropertyGroup><TargetFramework>$(Tfm)</TargetFramework></PropertyGroup></Project>', only10), 'net10.0');
    assert.equal(serverFramework(undefined, only10), 'net10.0');
    // No runtime found: the project's framework.
    assert.equal(serverFramework('<Project Sdk="MAUI-NT/0.1.0"></Project>', none), 'net10.0');
    assert.equal(serverFramework('<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>', none), 'net10.0');
  });

  it('reads frameworks and MAUI NT from Directory.Build.props and an artifacts folder', () => {
    write('repo/Directory.Build.props', '<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework><UseMauiNt>true</UseMauiNt></PropertyGroup></Project>');
    const app = write('repo/src/App/App.csproj', '<Project Sdk="Microsoft.NET.Sdk"></Project>');
    assert.deepEqual(targetFrameworks(frameworksText(app)!), ['net10.0']);
    assert.ok(isMauiNtProject(app));

    write('arts/Directory.Build.props', '<Project><PropertyGroup><UseArtifactsOutput>true</UseArtifactsOutput></PropertyGroup></Project>');
    const lib = write('arts/src/Lib/Lib.csproj', '<Project Sdk="Microsoft.NET.Sdk"></Project>');
    assert.ok(!isMauiNtProject(lib));
    const assets = write('arts/artifacts/obj/Lib/project.assets.json', '{"targets":{"net10.0":{"MauiNt.Drawn/1.0.0":{}}},"libraries":{"MauiNt.Drawn/1.0.0":{}}}');
    assert.equal(assetsFile(lib), assets);
    assert.ok(isMauiNtProject(lib));
    assert.deepEqual(targetFrameworks(frameworksText(lib)!), ['net10.0']);

    const named = write('named/App.csproj', '<Project><PropertyGroup><MSBuildProjectExtensionsPath>$(MSBuildProjectDirectory)/../build/$(MSBuildProjectName)/</MSBuildProjectExtensionsPath></PropertyGroup></Project>');
    const namedAssets = write('build/App/project.assets.json', '{}');
    assert.equal(assetsFile(named), namedAssets);

    write('mixed/Directory.Build.props', '<Project><PropertyGroup><MauiNtRoot>../MAUI-NT</MauiNtRoot></PropertyGroup></Project>');
    assert.ok(!isMauiNtProject(write('mixed/Maui/Maui.csproj', '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>')));

    // UseMauiNt with a condition; frameworks the props names only by a property, from the restore instead; an obj folder
    // written with backslashes.
    write('cond/Directory.Build.props', '<Project><PropertyGroup><TargetFramework>$(NetVersion)</TargetFramework><UseMauiNt Condition="\'$(UseMauiNt)\' == \'\'">true</UseMauiNt><MSBuildProjectExtensionsPath>$(MSBuildThisFileDirectory)obj\\$(MSBuildProjectName)\\</MSBuildProjectExtensionsPath></PropertyGroup></Project>');
    const conditioned = write('cond/src/App/App.csproj', '<Project Sdk="Microsoft.NET.Sdk"></Project>');
    assert.ok(isMauiNtProject(conditioned));
    const declared = write('cond/obj/App/project.assets.json', '{"targets":{"net10.0":{}}}');
    assert.equal(assetsFile(conditioned), declared);
    assert.deepEqual(targetFrameworks(frameworksText(conditioned)!), ['net10.0']);
  });

  it('finds the bundled server of the project\'s framework', () => {
    const server = join(root, 'server');
    assert.equal(bundledServer(server, undefined, () => true), undefined);
    const net10 = write('server/net10.0/MauiNT.Designer.Server.dll', '');
    const project10 = write('p10/App.csproj', '<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>');
    const sdkProject = write('p11/App.csproj', '<Project Sdk="MAUI-NT/0.1.0"></Project>');
    // The designer is built for net10.0 only (MAUI NT's framework): its server designs every project.
    assert.equal(bundledServer(server, project10, () => true), net10);
    assert.equal(bundledServer(server, sdkProject, () => true), net10);
    assert.equal(bundledServer(server, undefined, () => true), net10);
    assert.equal(bundledServer(server, undefined, m => m === 10), net10);
    unlinkSync(net10);
    const flat = write('server/MauiNT.Designer.Server.dll', '');
    assert.equal(bundledServer(server, sdkProject, () => true), flat);
    const output = 'Microsoft.AspNetCore.App 11.0.1 [/d]\nMicrosoft.NETCore.App 10.0.2 [/d]\n';
    // The server needs ASP.NET Core's runtime as well.
    assert.ok(!listsRuntime(output, 10));
    assert.ok(!listsRuntime(output, 11));
    assert.ok(listsRuntime(`${output}Microsoft.AspNetCore.App 10.0.2 [/d]\n`, 10));
  });

  it('offers "Open in MAUI NT Designer" on the workspace\'s MAUI NT XAML only, and asks before opening other XAML', async () => {
    const extension = vscode.extensions.all.find(e => e.packageJSON.name === 'mauint-designer')!;
    const api = (await extension.activate()) as TestApi;
    await api.designable.ready;
    const folder = vscode.workspace.workspaceFolders![0].uri;
    const file = (path: string): vscode.Uri => vscode.Uri.joinPath(folder, path);
    // The fixture's loose views (no project) and the MAUI NT project's App and Orders; not a WPF window.
    assert.ok(api.designable.has(file('View.xaml')));
    assert.ok(api.designable.has(file('App/Orders.xaml')));
    const window = file('Wpf/Window.xaml');
    await vscode.workspace.fs.writeFile(window, Buffer.from(`<Window ${wpf}/>`));
    try {
      assert.ok(!api.designable.has(window));
    } finally {
      await vscode.workspace.fs.delete(vscode.Uri.joinPath(folder, 'Wpf'), { recursive: true });
    }
    const manifest = extension.packageJSON.contributes.menus;
    for (const menu of [manifest['explorer/context'], manifest['editor/title']]) {
      const open = (menu as { command: string; when: string }[]).find(m => m.command === 'mauint.designer.open')!;
      assert.match(open.when, /resourcePath in mauintDesigner\.designableFiles/);
    }
  });
});
