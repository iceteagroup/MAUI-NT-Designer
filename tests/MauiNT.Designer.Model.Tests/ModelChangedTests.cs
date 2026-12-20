// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.ComponentModel;
using Microsoft.Maui.Controls;
using MauiNT.Designer.Extensibility;
using MauiNT.Designer.Extensibility.Model;
using MauiNT.Designer.Serialization.Xaml;

namespace MauiNT.Designer.Model.Tests;

/// <summary>
/// The model's change notifications (API 1.1): ModelService.ModelChanged once per outermost scope with the items added
/// and removed and the properties changed, ModelItem.PropertyChanged on the items that stay, nothing for a reverted
/// scope, a failing handler reported while the others still run; and ServiceManager.Subscribe.
/// </summary>
public sealed class ModelChangedTests
{
    private const string Form = """
        <Grid xmlns="http://schemas.microsoft.com/dotnet/2021/maui"
              xmlns:x="http://schemas.microsoft.com/winfx/2009/xaml"
              WidthRequest="600" HeightRequest="400">
            <Button x:Name="ok" Grid.Row="2" Text="OK"/>
            <VerticalStackLayout x:Name="stack">
                <Label Text="One"/>
            </VerticalStackLayout>
            <Grid x:Name="grid">
                <Grid.RowDefinitions>
                    <RowDefinition/>
                </Grid.RowDefinitions>
            </Grid>
        </Grid>
        """;

    private static (XamlModelService Model, List<ModelChangedEventArgs> Changes) Create()
    {
        var model = new XamlModelService(XamlDocument.Parse(Form.ReplaceLineEndings("\n")), new EditingContext());
        var changes = new List<ModelChangedEventArgs>();
        model.ModelChanged += (_, e) => changes.Add(e);
        return (model, changes);
    }

    [Fact]
    public void APropertySet_IsToldOnce_WithTheProperty_AndTheItemsPropertyChanged()
    {
        (XamlModelService model, List<ModelChangedEventArgs> changes) = Create();
        ModelItem ok = model.FromName("ok")!;
        var names = new List<string?>();
        ok.PropertyChanged += (_, e) => names.Add(e.PropertyName);

        using (ModelEditingScope scope = model.BeginEdit("Two values"))
        {
            ok.Properties["Text"].SetValue("Go");
            ok.Properties[typeof(Grid), "Row"].SetValue(3);
            Assert.Empty(changes);
            scope.Complete();
        }

        ModelChangedEventArgs change = Assert.Single(changes);
        Assert.Equal("Two values", change.Description);
        Assert.Empty(change.ItemsAdded);
        Assert.Empty(change.ItemsRemoved);
        Assert.Equal(["Grid.Row", "Text"], change.PropertiesChanged.Select(p => p.Name).Order(StringComparer.Ordinal));
        Assert.All(change.PropertiesChanged, p => Assert.Same(ok, p.Parent));
        Assert.Equal(["Grid.Row", "Text"], names.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void AddedAndRemovedItems_AreTold_AndACollectionPropertyAsChanged()
    {
        (XamlModelService model, List<ModelChangedEventArgs> changes) = Create();
        ModelItem stack = model.FromName("stack")!;
        ModelItem one = stack.Content[0];
        ModelItem badge = ModelFactory.CreateItem(model.Context, typeof(Entry));
        stack.Content.Add(badge);
        ModelChangedEventArgs added = Assert.Single(changes);
        Assert.Same(badge, Assert.Single(added.ItemsAdded));

        stack.Content.Remove(one);
        Assert.Same(one, Assert.Single(changes[1].ItemsRemoved));
        Assert.False(one.IsValid);

        ModelItem grid = model.FromName("grid")!;
        grid.Properties["RowDefinitions"].Collection.Add(ModelFactory.CreateItem(model.Context, typeof(RowDefinition)));
        Assert.Contains(changes[2].PropertiesChanged, p => p.Name == "RowDefinitions" && p.Parent == grid);
        Assert.Single(changes[2].ItemsAdded);
    }

    [Fact]
    public void ARevertedScope_TellsNothing_AndAMoveIsNeitherAddedNorRemoved()
    {
        (XamlModelService model, List<ModelChangedEventArgs> changes) = Create();
        ModelItem ok = model.FromName("ok")!;
        using (model.BeginEdit("Dropped"))
        {
            ok.Properties["Text"].SetValue("Go");
        }

        Assert.Empty(changes);

        model.FromName("stack")!.Content.Add(ok);
        ModelChangedEventArgs moved = Assert.Single(changes);
        Assert.Empty(moved.ItemsAdded);
        Assert.Empty(moved.ItemsRemoved);
    }

    [Fact]
    public void AFailingHandler_IsReported_AndTheOthersStillRun()
    {
        (XamlModelService model, List<ModelChangedEventArgs> changes) = Create();
        var failures = new List<Type>();
        model.CallbackFailed = (type, _) =>
        {
            failures.Add(type);
            return false;
        };
        model.ModelChanged += (_, _) => throw new InvalidOperationException("A handler failed on purpose.");
        model.ModelChanged += (_, e) => changes.Add(e);
        model.FromName("ok")!.Properties["Text"].SetValue("Go");
        model.FromName("ok")!.Properties["Text"].SetValue("Again");

        Assert.Equal([typeof(ModelChangedTests)], failures);
        Assert.Equal(4, changes.Count);
    }

    [Fact]
    public void ASubscriberToAService_IsCalledWhenItIsPublished_AndAtOnceWhenItIs()
    {
        var context = new EditingContext();
        var told = new List<ModelService>();
        context.Services.Subscribe<ModelService>(told.Add);
        Assert.Empty(told);
        var model = new XamlModelService(XamlDocument.Parse(Form.ReplaceLineEndings("\n")), context);
        Assert.Same(model, Assert.Single(told));

        var late = new List<ModelService>();
        context.Services.Subscribe<ModelService>(late.Add);
        Assert.Same(model, Assert.Single(late));

        context.Services.Unsubscribe<ModelService>(told.Add);
        context.Services.Publish<ModelService>(model);
        Assert.Single(told);
        Assert.Equal(2, late.Count);
    }
}
