// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using Microsoft.Maui.Controls;

namespace MauiNT.Designer.Model.Tests;

/// <summary>The event a double-click on an element creates a handler for (Phase 16l), for MAUI's controls.</summary>
public sealed class DefaultEventTests
{
    [Theory]
    [InlineData(typeof(Button), "Clicked")]
    [InlineData(typeof(ImageButton), "Clicked")]
    [InlineData(typeof(Entry), "TextChanged")]
    [InlineData(typeof(Editor), "TextChanged")]
    [InlineData(typeof(SearchBar), "SearchButtonPressed")]
    [InlineData(typeof(CheckBox), "CheckedChanged")]
    [InlineData(typeof(RadioButton), "CheckedChanged")]
    [InlineData(typeof(Switch), "Toggled")]
    [InlineData(typeof(Slider), "ValueChanged")]
    [InlineData(typeof(Stepper), "ValueChanged")]
    [InlineData(typeof(Picker), "SelectedIndexChanged")]
    [InlineData(typeof(DatePicker), "DateSelected")]
    [InlineData(typeof(CollectionView), "SelectionChanged")]
    [InlineData(typeof(CarouselView), "CurrentItemChanged")]
    [InlineData(typeof(ScrollView), "Scrolled")]
    [InlineData(typeof(MenuFlyoutItem), "Clicked")]
    public void AControlHasItsUsualEvent(Type type, string expected) => Assert.Equal(expected, DesignCommands.DefaultEvent(type));

    [Theory]
    [InlineData(typeof(Label))]
    [InlineData(typeof(Grid))]
    [InlineData(typeof(BoxView))]
    public void OtherElementsHaveNone(Type type) => Assert.Null(DesignCommands.DefaultEvent(type));

    [Fact]
    public void TheRootGetsLoaded()
    {
        Assert.Equal("Loaded", DesignCommands.DefaultEvent(typeof(ContentView), isRoot: true));
        Assert.Equal("Clicked", DesignCommands.DefaultEvent(typeof(Button), isRoot: true));
    }

    [Fact]
    public void ADefaultEventAttributeWins() => Assert.Equal("Pressed", DesignCommands.DefaultEvent(typeof(PressedButton)));

    [System.ComponentModel.DefaultEvent("Pressed")]
    private sealed class PressedButton : Button;
}
