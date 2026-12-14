// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Rendering;
using MauiNt;
using Microsoft.Maui.Platform.MauiGraphics;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// Renders the visible part of a document's headless MAUI NT window: the scene is recorded at the viewport's scale
/// (zoom × device pixel ratio), moved by its scroll position, and played into SDM pixels. The window is laid out at
/// 100% in design units, so zooming never moves a control. Use on the UI thread only.
/// </summary>
internal sealed class SurfaceRenderer(NtWindowHost host)
{
    /// <summary>Gets the window host.</summary>
    public NtWindowHost Host { get; } = host;

    /// <summary>Gets the window's scene.</summary>
    public MgRoot Root => Host.Root ?? throw new InvalidOperationException("The document's window has no scene.");

    /// <summary>Gets the document's size in design units.</summary>
    public (double Width, double Height) RootSize => (Root.Width, Root.Height);

    /// <summary>Runs MAUI layout now if anything asked for it.</summary>
    public void UpdateLayout() => Root.UpdateLayout();

    /// <summary>Renders the viewport.</summary>
    /// <param name="viewport">A valid viewport (<see cref="RenderViewport.Validate"/>).</param>
    /// <param name="reuse">A buffer to render into when it has the right size.</param>
    /// <returns>The pixels (BGRA, premultiplied), <see cref="RenderViewport.DeviceWidth"/> × <see cref="RenderViewport.DeviceHeight"/>.</returns>
    public PixelBuffer Render(RenderViewport viewport, PixelBuffer? reuse = null)
    {
        if (viewport.Validate() is { } problem)
        {
            throw new ArgumentException(problem, nameof(viewport));
        }

        int width = viewport.DeviceWidth;
        int height = viewport.DeviceHeight;
        UpdateLayout();
        using RenderPicture picture = Root.RecordViewport(viewport.Scale, viewport.ScrollX, viewport.ScrollY, width, height);
        RenderBitmap bitmap = (MgGraphics.Rasterizer ?? throw new InvalidOperationException("MAUI NT has no rasterizer."))(picture, width, height)
            ?? throw new InvalidOperationException("MAUI NT did not rasterize the frame.");
        PixelBuffer target = reuse is not null && reuse.Width == width && reuse.Height == height
            ? reuse
            : new PixelBuffer(width, height, new byte[width * height * 4]);
        ToBgra(bitmap.Pixels, target.Pixels, width * height);
        return target;
    }

    // RGBA (MAUI NT's bitmaps) to BGRA (the frame format), both premultiplied: a copy, then red and blue swapped in
    // 32-bit words, vectorized (frames are megabytes; a byte loop cost about 10 ms at 1920x1080).
    private static void ToBgra(byte[] rgba, byte[] bgra, int pixels)
    {
        Span<byte> target = bgra.AsSpan(0, pixels * 4);
        rgba.AsSpan(0, pixels * 4).CopyTo(target);
        if (!BitConverter.IsLittleEndian)
        {
            for (int b = 0; b < target.Length; b += 4)
            {
                (target[b], target[b + 2]) = (target[b + 2], target[b]);
            }

            return;
        }

        Span<uint> words = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, uint>(target);
        int i = 0;
        if (System.Numerics.Vector.IsHardwareAccelerated)
        {
            var keep = new System.Numerics.Vector<uint>(0xFF00FF00u);
            var low = new System.Numerics.Vector<uint>(0x000000FFu);
            Span<System.Numerics.Vector<uint>> vectors = System.Runtime.InteropServices.MemoryMarshal.Cast<uint, System.Numerics.Vector<uint>>(words);
            for (int v = 0; v < vectors.Length; v++)
            {
                System.Numerics.Vector<uint> p = vectors[v];
                vectors[v] = (p & keep) | ((p >> 16) & low) | ((p & low) << 16);
            }

            i = vectors.Length * System.Numerics.Vector<uint>.Count;
        }

        for (; i < words.Length; i++)
        {
            uint p = words[i];
            words[i] = (p & 0xFF00FF00u) | ((p >> 16) & 0xFFu) | ((p & 0xFFu) << 16);
        }
    }
}
