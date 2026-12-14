// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Core.Hosting;
using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// Data binding at design time, as MAUI has it: the design-time BindingContext (a d: property element with an object),
/// x:DataType, BindingContext bindings, resources and item templates as contexts; members; controls bound to a dropped
/// member; and the binding editor's sources (x:Reference, RelativeSource AncestorType, StaticResource).
/// </summary>
public sealed class DataBindingTests
{
    private const string Local = "clr-namespace:MauiNT.Designer.Model.Tests;assembly=MauiNT.Designer.Model.Tests";

    private const string Plain = """
        <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                             xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                             WidthRequest="600" HeightRequest="400">
            <Entry x:Name="box"/>
        </VerticalStackLayout>
        """;

    private static HostEdit SetContext(Type? type, int target = 0) => new()
    {
        Kind = HostEditKind.SetDataContext,
        Target = target,
        TypeNamespace = type is null ? null : $"clr-namespace:{type.Namespace};assembly={type.Assembly.GetName().Name}",
        TypeName = type?.Name,
    };

    [Fact]
    public async Task TheDesignTimeContextIsADesignPropertyElementWithItsObject()
    {
        (string set, string replaced, string removed) = await LiveDocument.RunAsync(Plain, doc =>
        {
            Assert.Null(doc.Design.Run(1, SetContext(typeof(OrderViewModel))).Error);
            string set = doc.Text;
            Assert.Null(doc.Design.Run(2, SetContext(typeof(Customer))).Error);
            string replaced = doc.Text;
            Assert.Null(doc.Design.Run(3, SetContext(null)).Error);
            return (set, replaced, doc.Text);
        });

        Assert.Equal(
            $"""
            <VerticalStackLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                                 xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                                 WidthRequest="600" HeightRequest="400" xmlns:d="http://schemas.microsoft.com/dotnet/2021/maui/design" xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006" mc:Ignorable="d" xmlns:local="{Local}">
                <d:VerticalStackLayout.BindingContext>
                    <local:OrderViewModel/>
                </d:VerticalStackLayout.BindingContext>
                <Entry x:Name="box"/>
            </VerticalStackLayout>
            """,
            set);
        Assert.Contains("<d:VerticalStackLayout.BindingContext>\n        <local:Customer/>\n    </d:VerticalStackLayout.BindingContext>\n    <Entry", replaced, StringComparison.Ordinal);
        Assert.DoesNotContain("BindingContext", removed, StringComparison.Ordinal);
        Assert.EndsWith("mc:Ignorable=\"d\" xmlns:local=\"" + Local + "\">\n    <Entry x:Name=\"box\"/>\n</VerticalStackLayout>", removed, StringComparison.Ordinal);

        // MAUI's loader creates the object in the designer, so the bindings show its values.
        string bound = set.Replace("<Entry x:Name=\"box\"/>", "<Entry x:Name=\"box\" Text=\"{Binding Number}\"/>", StringComparison.Ordinal);
        Assert.Equal("SO-1001", await LiveDocument.RunAsync(bound, doc => ((Entry)PropertyGrid.LiveObject(doc.Model.ItemAt(doc.IndexOf("box")))!).Text));
    }

    [Fact]
    public Task ATypeTheDesignerCannotCreateIsRefusedWithTheAlternative() => LiveDocument.RunAsync(Plain, doc =>
    {
        HostResponse refused = doc.Design.Run(1, SetContext(typeof(Invoice)));
        Assert.Equal(
            "Invoice has no public parameterless constructor, so the designer cannot create one as the design-time BindingContext. Give it one, or set x:DataType=\"Invoice\" in the XAML to type the bindings without design-time data.",
            refused.Error);
        Assert.Null(refused.Text);
        return true;
    });

    private const string Contexts = $"""
        <ContentPage xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                     xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                     xmlns:d="http://schemas.microsoft.com/dotnet/2021/maui/design"
                     xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                     xmlns:local="{Local}"
                     mc:Ignorable="d">
            <d:ContentPage.BindingContext>
                <local:OrderViewModel/>
            </d:ContentPage.BindingContext>
            <ContentPage.Resources>
                <local:Customer x:Key="vip" FullName="Grace"/>
                <local:UpperCaseConverter x:Key="upper"/>
                <Color x:Key="accent">Crimson</Color>
            </ContentPage.Resources>
            <VerticalStackLayout x:Name="outer">
                <Grid x:Name="details" BindingContext="{"{Binding Customer}"}">
                    <Label x:Name="name" Text="{"{Binding FullName}"}"/>
                </Grid>
                <CollectionView x:Name="lines" ItemsSource="{"{Binding Lines}"}" HeightRequest="80">
                    <CollectionView.ItemTemplate>
                        <DataTemplate>
                            <HorizontalStackLayout x:Name="row"/>
                        </DataTemplate>
                    </CollectionView.ItemTemplate>
                </CollectionView>
                <VerticalStackLayout x:Name="tags" BindableLayout.ItemsSource="{"{Binding Tags}"}">
                    <BindableLayout.ItemTemplate>
                        <DataTemplate>
                            <Label x:Name="tag" Text="{"{Binding .}"}"/>
                        </DataTemplate>
                    </BindableLayout.ItemTemplate>
                </VerticalStackLayout>
                <ContentView x:Name="typed" x:DataType="local:Customer"/>
                <ContentView x:Name="customer" BindingContext="{"{StaticResource vip}"}"/>
                <ContentView x:Name="made">
                    <ContentView.BindingContext>
                        <local:OrderLine/>
                    </ContentView.BindingContext>
                </ContentView>
                <ContentView x:Name="other" BindingContext="{"{x:Reference outer}"}"/>
            </VerticalStackLayout>
        </ContentPage>
        """;

    [Fact]
    public Task EachWayOfSettingTheContextIsRead() => LiveDocument.RunAsync(Contexts, doc =>
    {
        DataContextInfo Of(string name) => DataBindings.ContextOf(doc.Model.ItemAt(doc.IndexOf(name)));
        Assert.Equal(new DataContextInfo(typeof(OrderViewModel), "designInstance", 0, 0, string.Empty), Of("outer"));
        int details = doc.IndexOf("details");
        Assert.Equal(new DataContextInfo(typeof(Customer), "binding", details, 0, "Customer"), Of("name"));
        int lines = doc.IndexOf("lines");
        Assert.Equal((typeof(OrderLine), "template"), (Of("row").Type, Of("row").Source));
        Assert.Equal((typeof(string), "template"), (Of("tag").Type, Of("tag").Source));
        Assert.Equal(new DataContextInfo(typeof(Customer), "dataType", doc.IndexOf("typed"), doc.IndexOf("typed"), string.Empty), Of("typed"));
        Assert.Equal((typeof(Customer), "resource"), (Of("customer").Type, Of("customer").Source));
        Assert.Equal((typeof(OrderLine), "object"), (Of("made").Type, Of("made").Source));
        Assert.Equal(((Type?)null, "unknown"), (Of("other").Type, Of("other").Source));
        Assert.Equal(typeof(OrderLine), DataBindings.ItemsSourceItemType(doc.Model.ItemAt(lines)));
        return true;
    });

    [Fact]
    public Task TheMembersOfTheContextAndOfAPathAreListed() => LiveDocument.RunAsync(Contexts, doc =>
    {
        HostBindingResult root = doc.Design.BindingMembers(1, doc.IndexOf("outer"), string.Empty, null).Binding!;
        Assert.Equal(("MauiNT.Designer.Model.Tests.OrderViewModel", "designInstance", 0), (root.ContextType, root.Source, root.DeclaredOn));
        Assert.Equal(
            [
                "Number:string:scalar:-:False", "IsExpress:bool:scalar:-:False", "Customer:Customer:object:-:False",
                "Lines:ObservableCollection<OrderLine>:collection:OrderLine:True", "Tags:List<string>:collection:string:True", "Total:decimal:scalar:-:True",
                "Due:DateTime:scalar:-:False", "Save:ICommand:scalar:-:False",
            ],
            root.Members.Select(m => $"{m.Name}:{m.TypeName}:{m.Kind}:{m.ItemTypeName ?? "-"}:{m.IsReadOnly}"));

        HostBindingResult line = doc.Design.BindingMembers(2, 0, "Lines[0]", null).Binding!;
        Assert.Equal("OrderLine", line.PathType);
        Assert.Equal(["Product", "Quantity", "Price", "IsFree"], line.Members.Select(m => m.Name));

        // Source={x:Reference name} and RelativeSource Self: the element's own members, by name.
        HostBindingResult element = doc.Design.BindingMembers(3, 0, string.Empty, doc.IndexOf("name")).Binding!;
        Assert.Equal(("element", "Microsoft.Maui.Controls.Label"), (element.Source, element.ContextType));
        Assert.Contains(element.Members, m => m.Name == "Text");
        return true;
    });

    [Fact]
    public Task TheMembersOfAnAncestorTypeAndOfAResourceAreListed() => LiveDocument.RunAsync(Contexts, doc =>
    {
        int name = doc.IndexOf("name");
        HostBindingResult grid = doc.Design.BindingMembers(1, name, string.Empty, null, ancestorType: "Grid").Binding!;
        Assert.Equal(("Microsoft.Maui.Controls.Grid", "ancestor"), (grid.ContextType, grid.Source));
        Assert.Contains(grid.Members, m => m.Name == "RowDefinitions");

        // AncestorLevel counts the matching ancestors: the second layout up is the outer stack.
        HostBindingResult second = doc.Design.BindingMembers(2, name, "Spacing", null, ancestorType: "{x:Type Layout}", ancestorLevel: 2).Binding!;
        Assert.Equal(("Microsoft.Maui.Controls.VerticalStackLayout", "double"), (second.ContextType, second.PathType));
        Assert.Throws<InvalidOperationException>(() => doc.Design.BindingMembers(3, name, string.Empty, null, ancestorType: "CarouselView"));

        HostBindingResult vip = doc.Design.BindingMembers(4, name, string.Empty, null, resourceKey: "vip").Binding!;
        Assert.Equal(("MauiNT.Designer.Model.Tests.Customer", "resource"), (vip.ContextType, vip.Source));
        Assert.Equal(["FullName", "Email", "IsVip"], vip.Members.Select(m => m.Name));
        Assert.Throws<InvalidOperationException>(() => doc.Design.BindingMembers(5, name, string.Empty, null, resourceKey: "missing"));
        return true;
    });

    [Fact]
    public Task TheResourcesInScopeAreListedWithConvertersAndForAPropertysType() => LiveDocument.RunAsync(Contexts, doc =>
    {
        int name = doc.IndexOf("name");
        HostResource[] all = doc.Design.BindingResources(1, name).Binding!.Resources;
        Assert.Equal(["vip:Customer:False", "upper:UpperCaseConverter:True", "accent:Color:False"], all.Select(r => $"{r.Key}:{r.TypeName}:{r.IsConverter}"));

        // A colour fits a brush (MAUI converts it); MAUI has no system resources to add.
        Assert.Equal(["accent"], doc.Design.BindingResources(2, name, "Background", includeSystem: true).Binding!.Resources.Select(r => r.Key));
        Assert.Equal(["accent"], doc.Design.BindingResources(3, name, "TextColor").Binding!.Resources.Select(r => r.Key));
        Assert.Empty(doc.Design.BindingResources(4, name, "FontSize").Binding!.Resources);
        return true;
    });

    private const string Drops = $"""
        <AbsoluteLayout xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
                        xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
                        xmlns:d="http://schemas.microsoft.com/dotnet/2021/maui/design"
                        xmlns:mc="http://schemas.openxmlformats.org/markup-compatibility/2006"
                        xmlns:local="{Local}"
                        mc:Ignorable="d" WidthRequest="800" HeightRequest="600">
            <d:AbsoluteLayout.BindingContext>
                <local:OrderViewModel/>
            </d:AbsoluteLayout.BindingContext>
            <AbsoluteLayout.Resources>
                <local:Customer x:Key="vip"/>
            </AbsoluteLayout.Resources>
            <VerticalStackLayout x:Name="customer" BindingContext="{"{Binding Customer}"}" AbsoluteLayout.LayoutBounds="400,0,300,200"/>
            <CollectionView x:Name="lines" ItemsSource="{"{Binding Lines}"}" AbsoluteLayout.LayoutBounds="400,300,300,200">
                <CollectionView.ItemTemplate>
                    <DataTemplate>
                        <HorizontalStackLayout x:Name="row"/>
                    </DataTemplate>
                </CollectionView.ItemTemplate>
            </CollectionView>
            <VerticalStackLayout x:Name="resource" BindingContext="{"{StaticResource vip}"}" AbsoluteLayout.LayoutBounds="0,500,300,100"/>
        </AbsoluteLayout>
        """;

    private static HostEdit Drop(string path, int parent, double x = 0, double y = 0, int listedFor = 0) => new()
    {
        Kind = HostEditKind.AddBound,
        Target = parent,
        Indexes = [listedFor],
        Name = path,
        Items = [new HostPlacement(-1, x, y, 0, 0)],
    };

    [Fact]
    public async Task DroppedMembersBecomeBoundMauiControls()
    {
        string text = await LiveDocument.RunAsync(Drops, doc =>
        {
            foreach ((string path, double y) in new[] { ("Number", 0d), ("IsExpress", 50d), ("Total", 100d), ("Due", 150d), ("Save", 200d), ("Tags", 250d) })
            {
                HostResponse r = doc.Design.Run(1, Drop(path, 0, 10, y));
                Assert.Null(r.Error);
                Assert.Equal($"Bind {path}", r.Description);
            }

            return doc.Text;
        });

        Assert.Contains("<Entry Text=\"{Binding Number}\" AbsoluteLayout.LayoutBounds=\"10,0,160,44\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<CheckBox IsChecked=\"{Binding IsExpress}\" AbsoluteLayout.LayoutBounds=\"10,50,40,40\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<Label Text=\"{Binding Total}\" AbsoluteLayout.LayoutBounds=\"10,100,120,20\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<DatePicker Date=\"{Binding Due}\" AbsoluteLayout.LayoutBounds=\"10,150,160,44\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<Button Text=\"Save\" Command=\"{Binding Save}\" AbsoluteLayout.LayoutBounds=\"10,200,120,44\"/>", text, StringComparison.Ordinal);
        Assert.Contains("<CollectionView ItemsSource=\"{Binding Tags}\" AbsoluteLayout.LayoutBounds=\"10,250,160,100\"/>", text, StringComparison.Ordinal);

        // The written controls load, bound to the design-time object.
        await LiveDocument.RunAsync(text, doc => true);
    }

    [Fact]
    public async Task ACollectionOfObjectsGetsAnItemTemplateAndAnObjectItsDetails()
    {
        string text = await LiveDocument.RunAsync(Drops, doc =>
        {
            Assert.Null(doc.Design.Run(1, Drop("Lines", 0, 10, 10)).Error);
            Assert.Null(doc.Design.Run(2, Drop("Customer", 0, 10, 200)).Error);
            return doc.Text;
        });

        Assert.Contains(
            """
                <CollectionView ItemsSource="{Binding Lines}" AbsoluteLayout.LayoutBounds="10,10,300,160">
                    <CollectionView.ItemTemplate>
                        <DataTemplate x:DataType="local:OrderLine">
                            <Grid ColumnDefinitions="*,*,*,*" Padding="5">
                                <Label Grid.Column="0" Text="{Binding Product}"/>
                                <Label Grid.Column="1" Text="{Binding Quantity}"/>
                                <Label Grid.Column="2" Text="{Binding Price}"/>
                                <Label Grid.Column="3" Text="{Binding IsFree}"/>
                            </Grid>
                        </DataTemplate>
                    </CollectionView.ItemTemplate>
                </CollectionView>
            """,
            text,
            StringComparison.Ordinal);
        Assert.Contains(
            """
                <Grid BindingContext="{Binding Customer}" x:DataType="local:Customer" ColumnDefinitions="Auto,*" RowDefinitions="Auto,Auto,Auto" AbsoluteLayout.LayoutBounds="10,200,280,136">
                    <Label Grid.Row="0" Grid.Column="0" Margin="3" VerticalOptions="Center" Text="Full Name:"/>
                    <Entry Grid.Row="0" Grid.Column="1" Margin="3" Text="{Binding FullName}"/>
                    <Label Grid.Row="1" Grid.Column="0" Margin="3" VerticalOptions="Center" Text="Email:"/>
                    <Entry Grid.Row="1" Grid.Column="1" Margin="3" Text="{Binding Email}"/>
                    <Label Grid.Row="2" Grid.Column="0" Margin="3" VerticalOptions="Center" Text="Is Vip:"/>
                    <CheckBox Grid.Row="2" Grid.Column="1" IsChecked="{Binding IsVip}"/>
                </Grid>
            """,
            text,
            StringComparison.Ordinal);
        await LiveDocument.RunAsync(text, doc => true);
    }

    [Fact]
    public Task APathIsRebasedOntoTheDropTargetsContext() => LiveDocument.RunAsync(Drops, doc =>
    {
        // Into the panel whose BindingContext binds to Customer: Customer.Email becomes Email.
        Assert.Null(doc.Design.Run(1, Drop("Customer.Email", doc.IndexOf("customer"))).Error);
        Assert.Contains("<VerticalStackLayout x:Name=\"customer\" BindingContext=\"{Binding Customer}\" AbsoluteLayout.LayoutBounds=\"400,0,300,200\">\n        <Entry Text=\"{Binding Email}\" WidthRequest=\"160\" HeightRequest=\"44\"/>\n    </VerticalStackLayout>", doc.Text, StringComparison.Ordinal);

        // Into the item template: the item's member.
        Assert.Null(doc.Design.Run(2, Drop("Lines[0].Product", doc.IndexOf("row"))).Error);
        Assert.Contains("<HorizontalStackLayout x:Name=\"row\">\n                    <Entry Text=\"{Binding Product}\" WidthRequest=\"160\" HeightRequest=\"44\"/>\n                </HorizontalStackLayout>", doc.Text, StringComparison.Ordinal);

        // A member of the panel whose context is a resource, dropped into the item template: the resource is the Source.
        Assert.Null(doc.Design.Run(3, Drop("FullName", doc.IndexOf("row"), listedFor: doc.IndexOf("resource"))).Error);
        Assert.Contains("<Entry Text=\"{Binding FullName, Source={StaticResource vip}}\" WidthRequest=\"160\" HeightRequest=\"44\"/>", doc.Text, StringComparison.Ordinal);

        // A member of the order is not reachable from an order line: refused, nothing written.
        string before = doc.Text;
        HostResponse refused = doc.Design.Run(4, Drop("Number", doc.IndexOf("row")));
        Assert.StartsWith("'Number' of OrderViewModel cannot be bound here: this element's data context (OrderLine) does not start from that context", refused.Error, StringComparison.Ordinal);
        Assert.Equal(before, doc.Text);
        return true;
    });

    [Fact]
    public Task WithoutAContextADropIsRefused() => LiveDocument.RunAsync(Plain, doc =>
    {
        Assert.Equal("The element has no design-time data context; set one in the Data panel first.", doc.Design.Run(1, Drop("Number", 0)).Error);
        return true;
    });
}
