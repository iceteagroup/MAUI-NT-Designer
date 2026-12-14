// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using System.Text.Json;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace MauiNT.Designer.Server.Mcp;

/// <summary>
/// The MCP tools (M8). The names and conventions are shared with winforms-nt-designer so one
/// agent instruction works for both designers. Elements are named by x:Name or outline id; values are XAML
/// attribute text; every write is one undo step in the open designer; nothing is saved without maui_save.
/// </summary>
[McpServerToolType]
internal sealed class DesignerTools(DesignerBridge bridge)
{
    private const string ElementHelp = "The element: its x:Name, or its outline id such as e3 (e0 is the root).";

    [McpServerTool(Name = "maui_list_documents", ReadOnly = true, Idempotent = true)]
    [Description("Lists the documents open in a designer (only these can be read and edited): id, path, root type, whether they can be edited and have unsaved changes.")]
    public string ListDocuments() => bridge.ListDocuments();

    [McpServerTool(Name = "maui_get_outline", ReadOnly = true, Idempotent = true)]
    [Description("The element tree of a document: id, x:Name, type, parent, bounds in device-independent units, the slot in the parent's layout (child index; in a Grid row, column and spans; in an AbsoluteLayout x, y, width, height from AbsoluteLayout.LayoutBounds, AutoSize or a 0 to 1 proportion where AbsoluteLayout.LayoutFlags says so, and the flags), a Grid's row and column counts and spacing, and the layout properties set (WidthRequest, HeightRequest, Margin, Padding, HorizontalOptions, VerticalOptions, …).")]
    public Task<string> GetOutline([Description("The document id from maui_list_documents.")] int document, CancellationToken cancellationToken) =>
        bridge.GetOutlineAsync(document, cancellationToken);

    [McpServerTool(Name = "maui_get_properties", ReadOnly = true, Idempotent = true)]
    [Description("The properties of an element as the property grid shows them, attached ones included (Grid.Row): name, category, type, value, where the value comes from, whether it can be data bound, and the allowed values of enumerations.")]
    public Task<string> GetProperties(
        [Description("The document id.")] int document,
        [Description(ElementHelp)] string element,
        [Description("Only properties whose name or category contains this text (optional).")] string? filter = null,
        CancellationToken cancellationToken = default) =>
        bridge.GetPropertiesAsync(document, element, filter, cancellationToken);

    [McpServerTool(Name = "maui_render", ReadOnly = true, Idempotent = true)]
    [Description("Renders the document as the designer shows it and returns a PNG image.")]
    public async Task<CallToolResult> Render(
        [Description("The document id.")] int document,
        [Description("Zoom, 0.25 to 4 (default 1).")] double? zoom = null,
        CancellationToken cancellationToken = default)
    {
        (byte[] png, int width, int height) = await bridge.RenderAsync(document, zoom ?? 1, cancellationToken);
        return new CallToolResult
        {
            Content =
            [
                ImageContentBlock.FromBytes(png, "image/png"),
                new TextContentBlock { Text = $"{width} × {height} pixels." },
            ],
        };
    }

    [McpServerTool(Name = "maui_get_source", ReadOnly = true, Idempotent = true)]
    [Description("The document's XAML as the designer holds it, unsaved edits included. Read it to check a result; change it only through the designer tools.")]
    public Task<string> GetSource([Description("The document id.")] int document, CancellationToken cancellationToken) =>
        bridge.GetSourceAsync(document, cancellationToken);

    [McpServerTool(Name = "maui_list_toolbox", ReadOnly = true, Idempotent = true)]
    [Description("The controls that can be added: id, name, category, type and description; with a document, its project's own controls too.")]
    public Task<string> ListToolbox([Description("A document id, to include its project's controls (optional).")] int? document = null, CancellationToken cancellationToken = default) =>
        bridge.ListToolboxAsync(document, cancellationToken);

    [McpServerTool(Name = "maui_add_component", Destructive = false)]
    [Description("Adds a control to a layout, as one undo step. The placement names the slot in the parent's MAUI layout: a Grid cell {\"row\":1,\"column\":0,\"rowSpan\":1,\"columnSpan\":2}, an AbsoluteLayout position {\"x\":20,\"y\":40,\"width\":100,\"height\":30} (one AbsoluteLayout.LayoutBounds; a size not given is AutoSize) or a child position {\"index\":0} (stack and flex layouts); elsewhere width and height are WidthRequest and HeightRequest. Returns the new element's id.")]
    public Task<string> AddComponent(
        [Description("The document id.")] int document,
        [Description("The toolbox id (maui:Button) or the control's name (Button).")] string type,
        [Description("The layout or content host to add to: " + ElementHelp)] string parent,
        [Description("Where it goes in the parent's layout (optional).")] JsonElement? placement = null,
        CancellationToken cancellationToken = default) =>
        bridge.AddComponentAsync(document, type, parent, placement, cancellationToken);

    [McpServerTool(Name = "maui_set_properties", Destructive = false)]
    [Description("Sets properties of an element, all in one undo step. Values are XAML attribute text as the type converter reads it (invariant culture): \"OK\", \"12\", \"10,5,10,5\", \"Red\", \"Center\", \"{Binding Name}\", \"{StaticResource Accent}\"; attached properties by owner, \"Grid.Row\", \"AbsoluteLayout.LayoutBounds\"; null resets a property. A wrong name or value is refused and nothing is written.")]
    public Task<string> SetProperties(
        [Description("The document id.")] int document,
        [Description(ElementHelp)] string element,
        [Description("An object of property name to value text, for example {\"Text\": \"OK\", \"Margin\": \"8\", \"HorizontalOptions\": \"End\"}.")] JsonElement values,
        CancellationToken cancellationToken) =>
        bridge.SetPropertiesAsync(document, element, values, cancellationToken);

    [McpServerTool(Name = "maui_move", Destructive = false)]
    [Description("Moves an element, as one undo step, the way its MAUI layout places it: another Grid cell {\"row\":2,\"column\":1}, another AbsoluteLayout position {\"x\":10,\"y\":10} (the LayoutBounds parts not given are kept), another child position {\"index\":0} or another layout {\"parent\":\"stack\",\"index\":0, …}. WinForms concepts (location, anchor, Dock, size, bounds) are refused with the MAUI equivalent.")]
    public Task<string> Move(
        [Description("The document id.")] int document,
        [Description(ElementHelp)] string element,
        [Description("The new slot.")] JsonElement to,
        CancellationToken cancellationToken) =>
        bridge.MoveAsync(document, element, to, cancellationToken);

    [McpServerTool(Name = "maui_resize", Destructive = false)]
    [Description("Sets an element's size in device-independent units, as one undo step: in an AbsoluteLayout the width and height of its AbsoluteLayout.LayoutBounds (\"Auto\" is AutoSize; a proportional part is a fraction from 0 to 1), elsewhere WidthRequest and HeightRequest (\"Auto\" clears the request and lets the layout size it).")]
    public Task<string> Resize(
        [Description("The document id.")] int document,
        [Description(ElementHelp)] string element,
        [Description("{\"width\": 120, \"height\": 30}; either may be \"Auto\".")] JsonElement size,
        CancellationToken cancellationToken) =>
        bridge.ResizeAsync(document, element, size, cancellationToken);

    [McpServerTool(Name = "maui_delete", Destructive = true)]
    [Description("Deletes elements (with their children), as one undo step.")]
    public Task<string> Delete(
        [Description("The document id.")] int document,
        [Description("The elements: x:Names or outline ids.")] string[] elements,
        CancellationToken cancellationToken) =>
        bridge.DeleteAsync(document, elements, cancellationToken);

    [McpServerTool(Name = "maui_set_event", Destructive = false)]
    [Description("Wires an event to a handler: writes the attribute and adds the handler stub to the x:Class code-behind (written to disk at once, like a code edit). Needs a document with an x:Class.")]
    public Task<string> SetEvent(
        [Description("The document id.")] int document,
        [Description(ElementHelp)] string element,
        [Description("The event name, for example Clicked.")] string @event,
        [Description("The handler method name (optional; default name_Event).")] string? handler = null,
        CancellationToken cancellationToken = default) =>
        bridge.SetEventAsync(document, element, @event, handler, cancellationToken);

    [McpServerTool(Name = "maui_invoke_command", Destructive = false)]
    [Description("Runs a designer command: undo, redo, or one of an element's designer actions (the smart tag, for example a Grid's \"Add row\"); an unknown command lists the available ones.")]
    public Task<string> InvokeCommand(
        [Description("The document id.")] int document,
        [Description("undo, redo, or the action's name.")] string command,
        [Description("The element whose action to run (for actions): " + ElementHelp)] string? element = null,
        CancellationToken cancellationToken = default) =>
        bridge.InvokeCommandAsync(document, command, element, cancellationToken);

    [McpServerTool(Name = "maui_set_device", Destructive = false, Idempotent = true)]
    [Description("Sets the MAUI preview of every open document: the device whose screen a page fills (phone-android, phone-ios, tablet-android, tablet-ios, desktop-windows, desktop-mac, or desktop for the design size) and the platform and idiom the XAML sees (OnPlatform, OnIdiom, DeviceInfo). A device brings its own platform and idiom unless they are given. The documents load again; nothing in the source changes. With no arguments it only reads. Returns the preview's settings and every choice.")]
    public Task<string> SetDevice(
        [Description("The device id (optional).")] string? device = null,
        [Description("The platform the XAML sees: Default (MAUI NT's own), Android, iOS, MacCatalyst or WinUI (optional).")] string? platform = null,
        [Description("The idiom the XAML sees: Default, Phone, Tablet, Desktop, TV or Watch (optional).")] string? idiom = null,
        CancellationToken cancellationToken = default) =>
        bridge.SetDeviceAsync(device, platform, idiom, cancellationToken);

    [McpServerTool(Name = "maui_set_theme", Destructive = false, Idempotent = true)]
    [Description("Sets the themes every open document is drawn with: the app theme (System, Light or Dark: AppThemeBinding and the theme's colours) and the MAUI NT theme family (Native, Fluent, Material, iOS, Bootstrap, Breeze or Aero2). The documents load again; nothing in the source changes. With no arguments it only reads. Returns the preview's settings and every choice.")]
    public Task<string> SetTheme(
        [Description("The app theme: System, Light or Dark (optional).")] string? appTheme = null,
        [Description("The MAUI NT theme family (optional).")] string? ntTheme = null,
        CancellationToken cancellationToken = default) =>
        bridge.SetThemeAsync(appTheme, ntTheme, cancellationToken);

    [McpServerTool(Name = "maui_save", Destructive = false, Idempotent = true)]
    [Description("Saves the document to disk. The other tools only change the open document; nothing reaches the file until this.")]
    public Task<string> Save([Description("The document id.")] int document, CancellationToken cancellationToken) =>
        bridge.SaveAsync(document, cancellationToken);
}
