// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Diagnostics;
using MauiNT.Designer.Core.Rendering;
using MauiNT.Designer.Server.SurfaceHost;
using Microsoft.Extensions.Logging.Abstractions;

namespace MauiNT.Designer.Server.Tests;

/// <summary>The server's surface host across host failures and restarts (no project).</summary>
public sealed class SurfaceHostManagerTests
{
    // A host that exits (or is ended by its channel) is replaced: the documents open in a new host, which says why it
    // started. Every request failed until the user rebuilt or reloaded.
    [Fact]
    public async Task AHostThatExitsIsReplacedAndTheDocumentsOpenAgain()
    {
        await using var manager = new SurfaceHostManager(null, NullLogger.Instance) { RecoveryInterval = TimeSpan.Zero };
        await manager.StartAsync();
        HostDocument document = await manager.OpenAsync("sample:basic");
        int reloaded = 0;
        manager.Reloaded += () => Interlocked.Increment(ref reloaded);
        int failed = manager.HostProcessId!.Value;
        using (var process = Process.GetProcessById(failed))
        {
            process.Kill();
            await process.WaitForExitAsync();
        }

        var waited = Stopwatch.StartNew();
        while (manager.HostProcessId == failed || !manager.IsOpen(document) || Volatile.Read(ref reloaded) == 0)
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(60), "No new host showed the document within 60 s.");
            await Task.Delay(100);
        }

        Assert.NotNull(manager.HostProblem);
        byte[]? frame = await manager.RenderFrameAsync(document, 1, new RenderViewport { Zoom = 1, Dpr = 1, ScrollX = 0, ScrollY = 0, Width = 100, Height = 100 }, full: true, compression: false);
        Assert.NotNull(frame);

        // A reload of the user's: the problem is gone.
        await manager.ReloadAsync();
        Assert.Null(manager.HostProblem);
    }

    // The preview is the new host's: a preview change that does not get its host leaves the preview as it was.
    [Fact]
    public async Task APreviewChangeThatIsCancelledLeavesThePreview()
    {
        await using var manager = new SurfaceHostManager(null, NullLogger.Instance);
        await manager.StartAsync();
        MauiNT.Designer.Protocol.Messages.PreviewSettings before = manager.Preview;
        MauiNT.Designer.Protocol.Messages.PreviewSettings dark = MauiNT.Designer.Server.Editing.Preview.Defaults with { AppTheme = "Dark" };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.SetPreviewAsync(dark, new CancellationToken(canceled: true)));
        Assert.Same(before, manager.Preview);

        await manager.SetPreviewAsync(dark);
        Assert.Equal("Dark", manager.Preview.AppTheme);
    }
}
