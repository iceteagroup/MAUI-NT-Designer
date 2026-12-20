# Extending the MAUI NT designer

Designers for controls live in **design assemblies**, separate from the runtime control assemblies, and use only the
public API in `MauiNT.Designer.Extensibility`. The built-in designers (`src/MauiNT.Designer.Design`) use exactly the
same API; an architecture test enforces it. `samples/ThirdPartyControl` is a complete example of a vendor's control
and its design assembly, `samples/CustomControls/Design` one for a project's own controls.

The API has the shape of the WPF NT designer's (`WpfNT.Designer.Extensibility`), on MAUI types: `View` where WPF has
`FrameworkElement`, `VisualElement` for `UIElement`, `Microsoft.Maui.Graphics.Point`, `Size` and `Rect`,
`Microsoft.Maui.Thickness`, and `ModelService.MauiQualifier` for `WpfQualifier`.

The three NT designers ship their APIs as NuGet packages named alike: `IceTeaGroup.WinForms-NT.Designer.Extensibility`,
`IceTeaGroup.WPF-NT.Designer.Extensibility` and `IceTeaGroup.MAUI-NT.Designer.Extensibility`.

## Version

The API is **version 1, frozen** (M8). Its surface is `src/MauiNT.Designer.Extensibility/PublicAPI.Shipped.txt`; the
public API analyzers fail the build on any public change that is not listed, and `PublicAPI.Unshipped.txt` lists only
additions that design assemblies built against 1.0 survive: no abstract member and no member of a 1.0 interface
(`tests/MauiNT.Designer.Architecture.Tests`, `ThePublicApiIsFrozenAtVersionOne`).

**1.0** includes `ModelProperty.PropertyType` (the property's value type) and `ModelProperty.Value` (the value set in the
source: a property element's `ModelItem`, null for the items of a collection property, or attribute text or the
content property's element text converted to the property type). `ModelProperty.SetValue`
writes a new `ModelItem` as a property element and refuses a value that has no text form, rather than writing its type
name.

**1.1** adds `SnapLineProvider`, `SnapLine` and `SnapLineType`: snap lines a control declares itself, and change notifications: `ModelService.ModelChanged`
(`ModelChangedEventArgs`: the items added and removed and the properties changed, once per outermost editing scope,
for the user's edits too), `ModelItem.PropertyChanged` (`ModelItem` implements `INotifyPropertyChanged`), and
`ServiceManager.Subscribe` / `Unsubscribe` (called when a service is published, at once when it already is) with
`ServiceManager.CallbackFailed`. The document is loaded again after each change: a provider subscribes from the
context it is given and finds the new items there.

- The assembly version is `1.0.0.0` for every 1.x release, so a design assembly built against any 1.x loads in every
  later 1.x designer. The package and file versions carry the minor and patch numbers.
- A 1.x release may add members and types (listed in `PublicAPI.Unshipped.txt` until it ships, then moved to
  `PublicAPI.Shipped.txt`); it never removes or changes a shipped one. That would be version 2.

Reference the API without copying it: the designer loads its own copy, and a design assembly's copy is never used.
Each release attaches it as the NuGet package `IceTeaGroup.MAUI-NT.Designer.Extensibility` (its 1.x version, with the designer's
prerelease suffix, e.g. `1.0.0-preview.1`; docs/CI.md), and `publish.yml` pushes it to nuget.org. The package has no
dependencies: the design assembly gets MAUI NT from its control's MAUI-NT reference.

```xml
<Reference Include="MauiNT.Designer.Extensibility">
  <HintPath>path/to/MauiNT.Designer.Extensibility.dll</HintPath>
  <Private>false</Private>
</Reference>
```

## Where the designer finds design assemblies

For every assembly the project references (its copy-local files and its own output), the designer looks for
`<Name>.Design.dll`:

1. next to `<Name>.dll` (a project's own controls: build the design assembly into the project's output folder, as
   `samples/CustomControls` does), or
2. in the `design/` folder of the NuGet package the assembly comes from: for `<package>/lib/<tfm>/<Name>.dll`,
   the file `<package>/design/<Name>.Design.dll`.

Pack a design assembly into the `design/` folder of the control's package, so applications never ship it:

```xml
<None Include="path/to/Vendor.Gauge.Design.dll" Pack="true" PackagePath="design/" />
```

The surface host loads the project's assemblies and its design assemblies from shadow copies (the IDE can rebuild the
project while the designer shows it), with MAUI and MAUI NT always the designer's own, so there is one MAUI in the
process. It is restarted when the project's output or its `<Name>.Design.dll` is rebuilt, which loads the new
designers.

## XAML namespaces of controls

A dropped control of a project or vendor assembly is written with the XAML namespace its assembly maps its CLR
namespace to (`[assembly: XmlnsDefinition("urn:vendor:gauge", "Vendor")]`), with the prefix `[XmlnsPrefix]` suggests,
declared on the root when missing (`xmlns:vg="urn:vendor:gauge"`); an existing declaration of the URI or of the
`clr-namespace` is used first. Without `XmlnsDefinition`, the type is written as `clr-namespace:` (`local`). MAUI's own
types take the document's prefix for MAUI's namespace when it is not the default (`<maui:Button>`). Markup a designer
writes as text does not: write MAUI's markup extensions with `ModelService.MauiQualifier` (the empty string, or the
prefix and a colon):

```csharp
string m = item.Context.Services.GetService<ModelService>()?.MauiQualifier ?? string.Empty;
label.Properties["Text"].SetValue($"{{{m}Binding Name}}");   // {Binding Name} or {maui:Binding Name}
```

## Registering designers

A design assembly names its metadata providers with an assembly attribute; each returns an attribute table that
attaches feature providers and editors to control types, so the runtime assembly needs no designer attributes:

```csharp
[assembly: ProvideMetadata(typeof(GaugeMetadata))]

public sealed class GaugeMetadata : IProvideAttributeTable
{
    public AttributeTable AttributeTable
    {
        get
        {
            var b = new AttributeTableBuilder();
            b.AddCustomAttributes(typeof(Gauge), new FeatureAttribute(typeof(GaugeActions)), new FeatureAttribute(typeof(GaugeAdorner)));
            b.AddCustomAttributes(typeof(Gauge), nameof(Gauge.Value), new PropertyValueEditorAttribute(typeof(GaugeValueEditor)));
            return b.CreateTable();
        }
    }
}
```

`[Feature]` attributes placed directly on a control type work too. Lookup walks the type hierarchy: providers of
the type itself come first, then those of its base types; at the same type, later tables (project design assemblies)
win over earlier ones (the built-ins).

## The API

| Area | Types | Used for |
| --- | --- | --- |
| Model | `ModelItem`, `ModelProperty`, `ModelItemCollection`, `ModelEditingScope`, `ModelFactory`, `ModelService`, `ViewItem` | Reading and changing the document. Every change is a minimal edit of the XAML text; a scope is one undo step and is reverted when disposed without `Complete()`. `ModelService.ModelChanged` and `ModelItem.PropertyChanged` tell of every change once its outermost scope completes, the user's edits included (1.1). |
| Context | `EditingContext`, `ServiceManager`, `ContextItemManager`, `Selection`, `Tool`, `DesignView` | Document services and state. The designer sets `Selection` on every selection change, `Tool` when a toolbox item is picked and when the pointer is back, and `DesignView` (zoom, visible area, template scope) when one of them changes; `Items.Subscribe<T>` calls back on each change. `Services.Subscribe<T>` calls back when a service is published, at once when it already is (1.1). A subscriber that throws is reported like any extension failure. The context belongs to one load of the document: after a reload (an edit, a rebuild) providers get a new one, with the tool and view carried over and the selection sent again. |
| Layout | `PlacementAdapter`, `PlacementRequest`, `ParentAdapter` | How a layout positions children after a move, resize or drop (an `AbsoluteLayout`'s `LayoutBounds`, a `Grid`'s cell); which elements take children and in which order. |
| Visual | `AdornerProvider`, `AdornerPanel`, `AdornerPlacement` | MAUI NT views drawn above the selected element, in the server-rendered glyph layer (a transparent layer the IDE shows over the surface). |
| Selection | `SelectionBehavior` | Design-time views that follow the selection (a `ScrollView` scrolling it into view, a Shell showing the selected tab); they change the live view only, never the source. |
| Context menu | `ContextMenuProvider`, `MenuAction` | Entries of the surface's and the outline's context menu for a selection: a title, enabled, a check mark and children (a submenu). Choosing one runs `MenuAction.Execute(ModelItem[])` on the selection in one editing scope (one undo step), reverted when it throws. The providers of the primary selection's type are asked; their entries follow the designer's own under a separator. The built-in Edit Additional Templates submenu is such a provider (its entries name designer commands, `DesignerCommand`). |
| Snap lines | `SnapLineProvider`, `SnapLine`, `SnapLineType` | Lines of a control's own that other elements snap to while dragged or resized, as a WinForms `ControlDesigner.SnapLines` (1.1). The designer already snaps to every element's edges, the standard 8-unit spacing around it, its container's padding and its measured text baseline; a provider adds lines inside the control, such as the left edge of its text past an icon or its padding, offsets from the control's top-left corner. A `Baseline` line replaces the measured baseline, also when the control itself is dragged; the first one declared, most specific provider first, wins. Asked again on every layout. |
| Smart tags | `ActionProvider`, `DesignerActionMethod`, `DesignerActionProperty`, `DesignerActionHeader`, `DesignerActionText` | Entries of the smart-tag panel; a method runs in one editing scope. |
| Defaults | `DefaultInitializer` | Values a control gets when dropped from the toolbox. |
| Property editing | `PropertyValueEditor`, `ExtendedPropertyValueEditor`, `DialogPropertyValueEditor`, `CategoryEditor`, `PropertyValue`, `ItemTypeCatalog` | Editors are ordinary MAUI NT views, rendered by the designer and streamed to every IDE. A `CategoryEditor` shows above its category (one view, category order); an `ExtendedPropertyValueEditor`'s extended part opens inline below its row (and pops out into a dialog); a `DialogPropertyValueEditor` opens in a dialog of its `DialogSize`. The sample in `samples/CustomControls/Design` shows the extended path. A third-party editor is drawn on the light surface it was written for, whatever the IDE's theme. |
| Metadata | `AttributeTable`, `AttributeTableBuilder`, `IProvideAttributeTable`, `ProvideMetadataAttribute`, `FeatureAttribute`, `PropertyValueEditorAttribute`, `CategoryEditorAttribute` | Registration. |

## Toolbox items and icons

The toolbox is what the project uses: the controls of MAUI's XAML namespace (MAUI's and MAUI NT's, by the
assemblies' `[XmlnsDefinition]`), the controls of the project's references (its packages and the projects it
references) under their assembly's name, and the project's own controls. As in WinForms and WPF, a type's
`[ToolboxItem]` (System.ComponentModel's) decides: the nearest declaration on the type or a base type;
`[ToolboxItem(false)]` hides, except one inherited from another assembly (MAUI hides TemplatedView, not the controls
others derive from it). Without one a view is an item (a third-party or project control), any other element (a Shell
item, a toolbar item) only with `[ToolboxItem(true)]`. Abstract and non-creatable types, and those that declare
`[Obsolete]`, `[Browsable(false)]`, `[EditorBrowsable(Never)]` or `[DesignTimeVisible(false)]`, are never items. A
type's `[ToolboxItemFilter]`s are matched as Visual Studio's toolbox does (Require, Prevent, Allow; Custom asks the
designer whether the context takes the type) against the context's: the selected element if it takes children, else
the nearest element around it that does, else the root; for elements other than views, which go into the root's
collections, the root. Items the context refuses are listed disabled (greyed, not added or dragged; the server refuses
them too), and the toolbox lists again when the selection changes. MAUI's Shell items require
`Microsoft.Maui.Controls.Shell` and a page's toolbar and menu bar items `Microsoft.Maui.Controls.Page`, which Shell
and Page allow. A control's category is its `[Category]` (MAUI NT's modern
controls say Modern), else its assembly's name (MAUI's own by what they are: Common, Layouts, Items, Shapes); its description is its
`[Description]`, else the summary of its XML documentation. Choose Items (the toolbox's "Choose Items…") takes controls
out of a project's toolbox and puts them back. A control's toolbox icon is, in this order: its `[ToolboxBitmap]`
(System.Drawing's attribute, read by name, so any assembly may define it); an embedded `Namespace.Type.Icon.svg`
(or `.png`, `.bmp`, `.ico`; Visual Studio's convention) in the control's assembly **or in its design assembly**; the
toolbox's generic icon. `samples/ThirdPartyControl/Vendor.Gauge.Design` embeds `Vendor.Gauge.Icon.svg`.

## Fault isolation

Every call into a design assembly is isolated. When a provider throws, the changes it made are reverted, the next
less specific provider (finally the designer's base behaviour) is used, and the failure is reported to the IDE as a
warning diagnostic (`designer-extension`) with the stack trace. A provider that fails three times is disabled for
the session. A design assembly that cannot be loaded, or whose metadata provider throws, is reported the same way on
every document; the documents still open.
