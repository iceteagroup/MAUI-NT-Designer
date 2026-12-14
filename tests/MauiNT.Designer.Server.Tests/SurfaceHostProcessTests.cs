// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using MauiNT.Designer.Core.Hosting;
using MauiNT.Designer.Server.SurfaceHost;
using Microsoft.Extensions.Logging.Abstractions;

namespace MauiNT.Designer.Server.Tests;

/// <summary>The server's channel to a surface host process.</summary>
public sealed class SurfaceHostProcessTests
{
    // A request whose caller gives up while the host works on it: its answer is still read, so the next request gets
    // its own answer (the channel answered "request N instead of N+1" for ever after).
    [Fact]
    public async Task ACancelledRequestLeavesTheChannelInStep()
    {
        await using SurfaceHostProcess host = await SurfaceHostProcess.StartAsync(null, NullLogger.Instance);
        int cancelled = 0;
        for (int attempt = 0; attempt < 10 && cancelled < 3; attempt++)
        {
            using var cancel = new CancellationTokenSource();
            Task opening = host.OpenAsync("sample:basic", cancel.Token);
            await Task.Delay(attempt);
            await cancel.CancelAsync();
            try
            {
                await opening;
            }
            catch (OperationCanceledException)
            {
                cancelled++;
            }

            // Whatever happened to that request, the next one is answered.
            (int documentId, double width, _, _, _) = await host.OpenAsync("sample:basic");
            Assert.True(documentId > 0);
            Assert.Equal(800, width);
            Assert.False(host.IsBroken);
        }

        Assert.True(cancelled > 0, "No request was cancelled while the host worked on it.");
    }

    // MAUI NT's variables for applications are not the designer's: MAUINT_QUIT_AFTER ended the host, MAUINT_SNAPSHOT
    // wrote a file. The host drops them however it was started; the server does not pass them on.
    [Fact]
    public async Task MauiNtVariablesForApplicationsDoNotReachTheHost()
    {
        string snapshot = Path.Combine(Path.GetTempPath(), $"designer-snapshot-{Guid.NewGuid():N}.png");
        await using SurfaceHostProcess host = await SurfaceHostProcess.StartAsync(null, NullLogger.Instance, environment: new Dictionary<string, string?>
        {
            ["MAUINT_QUIT_AFTER"] = "0.5",
            ["MAUINT_SNAPSHOT"] = snapshot,
        });
        await Task.Delay(TimeSpan.FromSeconds(4));
        Assert.False(host.HasExited);
        (int documentId, _, _, _, _) = await host.OpenAsync("sample:basic");
        Assert.True(documentId > 0);
        Assert.False(File.Exists(snapshot));

        var environment = new Dictionary<string, string?>
        {
            ["MAUINT_QUIT_AFTER"] = "1",
            ["MAUINT_MCP"] = "1",
            ["MG_A11Y_DUMP"] = "1",
            ["mauint_verbose"] = "1",
            ["MAUINT_THEME"] = "Fluent",
            ["MAUINT_DEVICE_IDIOM"] = "Phone",
            ["MAUINT_DESIGNER_DEVICE_SIZE"] = "390x844",
            ["PATH"] = "/bin",
        };
        HostEnvironment.Clean(environment);
        Assert.Equal(["MAUINT_DESIGNER_DEVICE_SIZE", "MAUINT_DEVICE_IDIOM", "MAUINT_THEME", "PATH"], environment.Keys.Order(StringComparer.Ordinal));
    }

    private static readonly HostDeadlines Short = new(TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

    // A host that never answers (project code that blocks the UI thread) is ended at the request's deadline, whether
    // its caller can cancel or not: it held the server's locks for ever.
    [Fact]
    public async Task AHostThatDoesNotAnswerIsEndedAtTheRequestsDeadline()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // the stand-in host is a shell
        }

        await using FakeHost fake = await FakeHost.StartAsync(Short);
        int failed = 0;
        fake.Host.Failed += _ => Interlocked.Increment(ref failed);
        var waited = Stopwatch.StartNew();
        Task opening = fake.Host.OpenAsync("never", CancellationToken.None);
        Assert.Equal(HostOperation.Open, (await fake.Channel.ReadRequestAsync())!.Operation);
        SurfaceHostException e = await Assert.ThrowsAsync<SurfaceHostException>(() => opening.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Contains("did not answer", e.Message, StringComparison.Ordinal);
        Assert.True(waited.Elapsed < TimeSpan.FromSeconds(15));
        Assert.True(fake.Host.IsBroken);
        Assert.Equal(1, failed);
        await WaitUntil(() => fake.Host.HasExited);

        // Every later request fails at once.
        await Assert.ThrowsAsync<SurfaceHostException>(() => fake.Host.QueryAsync(new HostRequest { Id = 0, Operation = HostOperation.Ping }).WaitAsync(TimeSpan.FromSeconds(5)));
    }

    // The start has a deadline of its own: a host that connects and never answers its first ping is ended.
    [Fact]
    public async Task AHostThatDoesNotAnswerItsFirstPingIsEnded()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        (ProcessStartInfo info, Task<SurfaceHostProcess> starting) = FakeHost.Start(Short with { Start = TimeSpan.FromSeconds(2) });
        await using NamedPipeClientStream pipe = await FakeHost.ConnectAsync(info);
        await Assert.ThrowsAsync<SurfaceHostException>(() => starting.WaitAsync(TimeSpan.FromSeconds(20)));
    }

    // An answer that is not one (a wrong length) breaks the channel: the host is ended, later requests fail at once.
    [Fact]
    public async Task AMalformedAnswerEndsTheHost()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await using FakeHost fake = await FakeHost.StartAsync(Short with { Load = TimeSpan.FromSeconds(30) });
        Task opening = fake.Host.OpenAsync("malformed");
        await fake.Channel.ReadRequestAsync();
        byte[] garbage = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(garbage, -5);
        await fake.Pipe.WriteAsync(garbage);
        await fake.Pipe.FlushAsync();
        SurfaceHostException e = await Assert.ThrowsAsync<SurfaceHostException>(() => opening.WaitAsync(TimeSpan.FromSeconds(20)));
        Assert.Contains("connection failed", e.Message, StringComparison.Ordinal);
        Assert.True(fake.Host.IsBroken);
        await WaitUntil(() => fake.Host.HasExited);
    }

    // A request whose caller gave up is still bound by its deadline: a host that never answers it is ended.
    [Fact]
    public async Task AnAbandonedRequestThatIsNeverAnsweredEndsTheHost()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await using FakeHost fake = await FakeHost.StartAsync(Short with { Other = TimeSpan.FromSeconds(2) });
        using var cancel = new CancellationTokenSource();
        Task laying = fake.Host.LayoutAsync(1, cancel.Token);
        await fake.Channel.ReadRequestAsync();
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => laying);
        Assert.False(fake.Host.IsBroken);
        await WaitUntil(() => fake.Host.IsBroken && fake.Host.HasExited);
    }

    // An open whose caller gave up, answered later: the host closes the document again (it stayed there, unused).
    [Fact]
    public async Task AnAbandonedOpenThatSucceedsIsClosedAgain()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        await using FakeHost fake = await FakeHost.StartAsync(Short with { Load = TimeSpan.FromSeconds(30) });
        using var cancel = new CancellationTokenSource();
        Task opening = fake.Host.OpenAsync("late", cancel.Token);
        HostRequest open = (await fake.Channel.ReadRequestAsync())!;
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => opening);
        await fake.Channel.WriteAsync(new HostResponse { Id = open.Id, Ok = true, DocumentId = 7, RootWidth = 1, RootHeight = 1 }, default);
        HostRequest close = (await fake.Channel.ReadRequestAsync().WaitAsync(TimeSpan.FromSeconds(20)))!;
        Assert.Equal(HostOperation.Close, close.Operation);
        Assert.Equal(7, close.DocumentId);
        await fake.Channel.WriteAsync(new HostResponse { Id = close.Id, Ok = true }, default);
        Assert.False(fake.Host.IsBroken);
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(waited.Elapsed < TimeSpan.FromSeconds(20), "The condition was not met within 20 s.");
            await Task.Delay(50);
        }
    }

    // A process that stands in for the surface host (it only waits for its stdin to close); the test answers on its
    // channel.
    private sealed class FakeHost : IAsyncDisposable
    {
        private FakeHost(SurfaceHostProcess host, NamedPipeClientStream pipe)
        {
            Host = host;
            Pipe = pipe;
            Channel = new HostChannel(pipe, pipe);
        }

        public SurfaceHostProcess Host { get; }

        public NamedPipeClientStream Pipe { get; }

        public HostChannel Channel { get; }

        public static (ProcessStartInfo Info, Task<SurfaceHostProcess> Starting) Start(HostDeadlines deadlines)
        {
            ProcessStartInfo info = SurfaceHostProcess.HostStartInfo();
            info.FileName = "sh";
            info.ArgumentList.Clear();
            info.ArgumentList.Add("-c");
            info.ArgumentList.Add("exec cat > /dev/null");
            // The arguments, the channel's pipe among them, are complete when StartAsync returns its task.
            return (info, SurfaceHostProcess.StartAsync(null, NullLogger.Instance, deadlines: deadlines, startInfo: info));
        }

        public static async Task<NamedPipeClientStream> ConnectAsync(ProcessStartInfo info)
        {
            string name = info.ArgumentList[info.ArgumentList.IndexOf("--channel") + 1];
            var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(TimeSpan.FromSeconds(20), CancellationToken.None);
            return pipe;
        }

        public static async Task<FakeHost> StartAsync(HostDeadlines deadlines)
        {
            (ProcessStartInfo info, Task<SurfaceHostProcess> starting) = Start(deadlines);
            NamedPipeClientStream pipe = await ConnectAsync(info);
            var channel = new HostChannel(pipe, pipe);
            HostRequest ping = (await channel.ReadRequestAsync())!;
            await channel.WriteAsync(new HostResponse { Id = ping.Id, Ok = true }, default);
            return new FakeHost(await starting, pipe);
        }

        public async ValueTask DisposeAsync()
        {
            await Host.DisposeAsync();
            await Pipe.DisposeAsync();
        }
    }
}
