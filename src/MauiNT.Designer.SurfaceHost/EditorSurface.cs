// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNt;
using MauiNt.Platform.Headless;
using MauiNt.Platform.Windowing;
using MauiNT.Designer.Design;
using MauiNT.Designer.Extensibility.PropertyEditing;
using Microsoft.Maui.Platform.MauiGraphics;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// An interactive property editor: the editor's MAUI NT view in a headless window of its own, so pointer and keyboard
/// input from the client can be injected into it, rendered where it is. Use on the UI thread.
/// </summary>
internal sealed class EditorSurface
{
    private readonly MauiUi ui;
    private readonly ContentPage page;
    private readonly HeadlessWindow input;
    private readonly int slot;

    // The designer's list the last click was on: it takes the arrow keys (MAUI has no keyboard list of its own).
    private EditorListView? keyTarget;

    /// <summary>
    /// Gets or sets a value indicating whether the element the editor edits is gone (Phase 16h): it is not rebuilt again
    /// (never on whatever element now has its index) and takes no input; the server closes it.
    /// </summary>
    public bool Lost { get; set; }

    /// <summary>Gets the title of the dialog the editor is shown in (a dialog editor's own title; M7), or null.</summary>
    public string? Title { get; init; }

    public EditorSurface(MauiUi ui, int owner, int element, string property, View editor, ItemTypeCatalog? catalog = null, MauiNT.Designer.Protocol.Messages.EditorTheme? theme = null, bool themed = true)
    {
        this.ui = ui;
        Catalog = catalog;
        Theme = theme;
        Themed = themed;
        Owner = owner;
        Element = element;
        Property = property;
        page = new ContentPage { Content = editor, Padding = 0 };
        EditorTheming.Apply(page, theme, themed);
        (double width, double height) = RequestedSize(editor);

        // Each editor window has a place of its own on the headless screen: the platform tracks the pointer in screen
        // coordinates, so overlapping editors (the property grid shows several, Phase 16d) would take each other's input.
        slot = Slots.Take();
        var window = new Window(page) { Width = width, Height = height, X = ScreenSlots.Width * slot, Y = 0, Title = "MAUI NT Designer editor" };
        NtWindowHost host = ui.Application.Open(window);
        input = host.PlatformWindow as HeadlessWindow ?? throw new InvalidOperationException("Interactive editors need the headless platform.");
        Renderer = new SurfaceRenderer(host);
        Renderer.UpdateLayout();
        if (width <= 0 || height <= 0 || editor.WidthRequest < 0 || editor.HeightRequest < 0)
        {
            // Without a requested size the editor is as large as it wants to be.
            Size wanted = ((IView)editor).Measure(double.PositiveInfinity, double.PositiveInfinity);
            window.Width = Math.Max(1, Math.Ceiling(wanted.Width));
            window.Height = Math.Max(1, Math.Ceiling(wanted.Height));
            Renderer.UpdateLayout();
        }

        Focus();
    }

    /// <summary>Gets the host document id of the document whose property this edits.</summary>
    public int Owner { get; }

    /// <summary>Gets the edited element's index.</summary>
    public int Element { get; }

    /// <summary>Gets the edited property.</summary>
    public string Property { get; }

    /// <summary>Gets the types the editor offers for new items (Phase 16e), published again when it is rebuilt.</summary>
    public ItemTypeCatalog? Catalog { get; }

    /// <summary>Gets the renderer.</summary>
    public SurfaceRenderer Renderer { get; }

    /// <summary>
    /// Gets a value indicating whether the editor follows the designer's theme (the designer's own editors); third-party
    /// editors stay on the light surface they were written for.
    /// </summary>
    public bool Themed { get; }

    /// <summary>Gets the colours the editor is drawn with (null: light), kept when it is rebuilt.</summary>
    public MauiNT.Designer.Protocol.Messages.EditorTheme? Theme { get; private set; }

    /// <summary>Draws the editor in new colours; it keeps its state (typed text, selection, focus).</summary>
    public void SetTheme(MauiNT.Designer.Protocol.Messages.EditorTheme? theme)
    {
        Theme = theme;
        EditorTheming.Apply(page, theme, Themed);
        Renderer.UpdateLayout();
    }

    /// <summary>Injects pointer input (design units = window pixels).</summary>
    public void Pointer(string kind, double x, double y, int clickCount, double deltaY)
    {
        Focus();
        switch (kind)
        {
            case "move":
                input.MouseMove(x, y);
                break;
            case "down":
                keyTarget = ListAt(x, y);
                input.MouseMove(x, y);
                input.MouseDown(x, y, PointerButton.Left, Math.Max(1, clickCount));
                break;
            case "up":
                input.MouseUp(x, y);
                break;
            case "wheel":
                input.Wheel(x, y, -deltaY / 100);
                break;
        }

        Renderer.UpdateLayout();
    }

    /// <summary>Injects a key: printable characters are typed, named keys pressed; a designer list takes its arrows.</summary>
    public void Key(string key, KeyModifiers modifiers)
    {
        Focus();
        if (keyTarget is { } list && modifiers == KeyModifiers.None && list.HandleKey(key))
        {
            Renderer.UpdateLayout();
            return;
        }

        if (key.Length == 1 && (modifiers & (KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            input.Type(key);
        }
        else if (VirtualKey(key) is int vk)
        {
            input.Key(vk, modifiers);
        }

        Renderer.UpdateLayout();
    }

    public void Close()
    {
        if (current == this)
        {
            current = null;
        }

        ui.Application.Close(Renderer.Host);
        Slots.Release(slot);
    }

    // The window size the editor asks for: its requested size (a dialog's content, a category block), else unknown.
    private static (double Width, double Height) RequestedSize(View editor) =>
        editor.WidthRequest > 0 && editor.HeightRequest > 0 ? (editor.WidthRequest, editor.HeightRequest) : (400, 300);

    // The designer list under a point, if any.
    private EditorListView? ListAt(double x, double y)
    {
        foreach (EditorListView list in page.GetVisualTreeDescendants().OfType<EditorListView>())
        {
            if (LayoutCapture.ViewOf(list) is { } view && view.BoundsInRoot().Contains(x, y))
            {
                return list;
            }
        }

        return null;
    }

    // Several editors can be open at once (the property grid's category and extended editors, Phase 16d): the one that
    // takes input becomes the active window, and the pointer leaves the one that had it before.
    private void Focus()
    {
        if (current == this)
        {
            return;
        }

        if (current is { } previous)
        {
            previous.input.MouseLeave();
            previous.input.Activate(false);
        }

        current = this;
        input.Activate();
    }

    [ThreadStatic]
    private static EditorSurface? current;

    // The editors' places on the headless screen; a closed editor frees its place.
    [ThreadStatic]
    private static ScreenSlots? slots;

    private static ScreenSlots Slots => slots ??= new ScreenSlots();

    private static int? VirtualKey(string key) => key switch
    {
        "Enter" => 0x0D,
        "Tab" => 0x09,
        "Backspace" => 0x08,
        "Escape" => 0x1B,
        "Delete" => 0x2E,
        "ArrowLeft" => 0x25,
        "ArrowUp" => 0x26,
        "ArrowRight" => 0x27,
        "ArrowDown" => 0x28,
        "Home" => 0x24,
        "End" => 0x23,
        " " => 0x20,
        _ when key.Length == 1 && char.IsLetterOrDigit(key[0]) => char.ToUpperInvariant(key[0]),
        _ => null,
    };
}

/// <summary>
/// Places on the headless screen for editor windows (Phase 16d): each open editor has its own, so editors never
/// overlap; the lowest free place is taken and a closed editor gives its place back.
/// </summary>
internal sealed class ScreenSlots
{
    /// <summary>The width of a place, in design units (wider than any editor).</summary>
    public const double Width = 4096;

    private readonly SortedSet<int> free = [];
    private int next;

    /// <summary>Takes the lowest free place.</summary>
    public int Take()
    {
        if (free.Count > 0)
        {
            int slot = free.Min;
            free.Remove(slot);
            return slot;
        }

        return next++;
    }

    /// <summary>Gives a place back.</summary>
    public void Release(int slot)
    {
        if (slot >= 0 && slot < next)
        {
            free.Add(slot);
        }
    }

    /// <summary>Gets the number of places taken.</summary>
    public int InUse => next - free.Count;
}
