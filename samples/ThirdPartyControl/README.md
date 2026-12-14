# ThirdPartyControl

A control as a vendor ships it, and its designer as a separate design assembly, loaded the way a package is
(docs/EXTENSIBILITY.md):

- `Vendor.Gauge` — the runtime assembly: `Vendor.Gauge` (a bar gauge, a `GraphicsView`) and `Vendor.BrokenPanel` (an
  `AbsoluteLayout` whose designer fails on purpose, to show fault isolation). It references only MAUI NT; it carries no
  designer code. Its XAML namespace is `urn:vendor:gauge` (prefix `vg`).
- `Vendor.Gauge.Design` — the design assembly. It references the runtime assembly and `MauiNT.Designer.Extensibility`
  only, and attaches through an attribute table (`[assembly: ProvideMetadata]`):
  - a default initializer (a dropped gauge starts at 50 of 100),
  - smart-tag actions (Fill, Empty, the Value property),
  - a context menu entry (Reset needle, disabled while a toolbox item is being placed),
  - a property value editor for `Value` (a slider),
  - an adorner (a value badge below the selected gauge, drawn in the server-rendered glyph layer),
  - a toolbox icon (`Vendor.Gauge.Icon.svg`, an embedded resource),
  - a placement adapter for `BrokenPanel` that always throws.
- `Consumer` — a project that uses the gauge from a package-shaped folder (`<package>/lib/net10.0/Vendor.Gauge.dll`
  and `<package>/design/Vendor.Gauge.Design.dll`); `GaugeView.xaml` is the document to open.

The projects build against the MAUI NT tree like the other samples (`samples/Directory.Build.props`); the design
assembly finds `MauiNT.Designer.Extensibility.dll` in this repository's Release output (`MauiNtDesignerExtensibility`).

`tests/MauiNT.Designer.Server.Tests/ThirdPartyTests.cs` (and `shared/web-client/e2e/extensions.spec.ts`) lays out the
package folder from the built assemblies, builds the consumer against it and checks every feature through the protocol.
