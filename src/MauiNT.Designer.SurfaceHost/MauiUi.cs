// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNt;
using Microsoft.Maui.Platform.MauiGraphics;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// MAUI NT in the surface host: a <see cref="NtMauiApplication"/> on the headless platform, its UI loop on a thread of
/// its own. Every document is a window of it (<see cref="OpenWindow"/>); the host's request loop calls in with
/// <see cref="InvokeAsync{T}(Func{T})"/>. The application has no window of its own and keeps running when the last
/// document closes.
/// </summary>
internal sealed class MauiUi : IDisposable
{
    private static readonly TaskCompletionSource<DesignerMauiApplication> Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private static MauiUi? current;
    private readonly Thread thread;

    private MauiUi(Thread thread, DesignerMauiApplication application)
    {
        this.thread = thread;
        Application = application;
    }

    /// <summary>Raised on the UI thread for an exception that escaped a posted action.</summary>
    public event Action<Exception>? UnhandledException;

    /// <summary>Gets the MAUI NT application.</summary>
    public DesignerMauiApplication Application { get; }

    /// <summary>Starts MAUI NT once per process (MAUI's application is a process-wide singleton) and waits until it runs.</summary>
    public static async Task<MauiUi> StartAsync()
    {
        if (current is not null)
        {
            return current;
        }

        var thread = new Thread(() =>
        {
            try
            {
                NtMauiApplication.Run<DesignerMauiApplication>([]);
            }
            catch (Exception e)
            {
                Started.TrySetException(e);
            }
        })
        {
            IsBackground = true,
            Name = "Surface host UI (MAUI NT)",
        };
        thread.Start();
        DesignerMauiApplication application = await Started.Task.ConfigureAwait(false);
        current = new MauiUi(thread, application);
        return current;
    }

    /// <summary>Runs a function on the UI thread.</summary>
    public Task<T> InvokeAsync<T>(Func<T> function)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(() =>
        {
            try
            {
                done.SetResult(function());
            }
            catch (Exception e)
            {
                done.SetException(e);
            }
        });
        return done.Task;
    }

    /// <summary>Runs an action on the UI thread.</summary>
    public Task InvokeAsync(Action action) => InvokeAsync(() =>
    {
        action();
        return true;
    });

    private void Post(Action action)
    {
        NtUiLoop loop = NtUiLoop.Current ?? throw new InvalidOperationException("MAUI NT's UI loop is not running.");
        loop.Post(() =>
        {
            try
            {
                action();
            }
            catch (Exception e)
            {
                UnhandledException?.Invoke(e);
                throw;
            }
        });
    }

    /// <summary>
    /// Opens a headless window for a document. Call on the UI thread. The window's page is <paramref name="page"/>;
    /// its size is the document's design size.
    /// </summary>
    public NtWindowHost OpenWindow(Page page, double width, double height)
    {
        var window = new Window(page) { Width = width, Height = height, Title = "MAUI NT Designer" };
        return Application.Open(window);
    }

    public void Dispose()
    {
        // The UI thread is a background thread: it ends with the process.
        GC.KeepAlive(thread);
    }

    /// <summary>The designer's MAUI NT application.</summary>
    internal sealed class DesignerMauiApplication : NtMauiApplication
    {
        private Window? next;

        /// <summary>Gets the number of open windows (the documents' and the first, empty one).</summary>
        public int WindowCount => WindowHosts.Count;

        /// <summary>Opens a window for a document (on the UI thread) and returns its host.</summary>
        public NtWindowHost Open(Window window)
        {
            next = window;
            int before = WindowHosts.Count;
            try
            {
                OpenWindow(null);
            }
            catch
            {
                // The page's code threw while its window was being made (its handlers are created): MAUI NT has the
                // window's host but not the window, so nothing could close it later.
                if (WindowHosts.Count > before)
                {
                    WindowHosts[^1].Close();
                }

                throw;
            }
            finally
            {
                next = null;
            }

            return WindowHosts[^1];
        }

        /// <summary>Closes a document's window (on the UI thread).</summary>
        public void Close(NtWindowHost host)
        {
            if (host.Root?.VirtualWindow is { } window)
            {
                CloseWindow(window);
            }
        }

        internal Window CreateDocumentWindow() => next ?? new Window(new ContentPage()) { Width = 1, Height = 1 };

        protected override MauiApp CreateMauiApp()
        {
            MauiAppBuilder builder = MauiApp.CreateBuilder();
            builder.UseMauiNt<DesignerApplication>();
            return builder.Build();
        }

        protected override void OnStarted()
        {
            base.OnStarted();
            // MAUI NT's modern controls (M5) are in MAUI's default XAML namespace: their assembly is loaded before any
            // XAML, so MAUI's XAML finds its namespace mappings (a page may use them without code that loads it).
            _ = typeof(MauiNt.Modern.ChipLabel).Assembly;
            Microsoft.Maui.Controls.Xaml.Design.DesignXamlLoader.IsDesignModeEnabled = true;
            // The surface shows end states: a flyout the selection opens, a page pushed or a tab switched are there at
            // once (M6), not halfway through MAUI NT's transitions when the layout is captured.
            Microsoft.Maui.Platform.MauiGraphics.MgAccessibilitySettings.ReduceMotion = true;
            AppResources.Install();
            Started.TrySetResult(this);
        }

        // The designer keeps running without windows: documents come and go.
        protected override void OnLastWindowClosed()
        {
        }
    }

    /// <summary>The MAUI application: an empty first window (MAUI opens one at startup), then the documents' windows.</summary>
    internal sealed class DesignerApplication : Application
    {
        protected override Window CreateWindow(IActivationState? activationState) =>
            ((DesignerMauiApplication)MgMauiApplication.Current).CreateDocumentWindow();
    }
}
