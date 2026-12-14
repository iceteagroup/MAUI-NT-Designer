// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows.Input;

namespace MauiNT.Designer.Model.Tests;

/// <summary>An order with its customer and lines: the data the binding tests design with.</summary>
public sealed class OrderViewModel
{
    public string Number { get; set; } = "SO-1001";

    public bool IsExpress { get; set; }

    public Customer Customer { get; set; } = new();

    public ObservableCollection<OrderLine> Lines { get; } = [new() { Product = "Tea", Quantity = 2, Price = 3.5m }];

    public List<string> Tags { get; } = ["new"];

    public decimal Total => Lines.Sum(l => l.Quantity * l.Price);

    public DateTime Due { get; set; } = new(2026, 12, 24, 0, 0, 0, DateTimeKind.Unspecified);

    public ICommand? Save { get; set; }
}

/// <summary>A customer.</summary>
public sealed class Customer
{
    public string FullName { get; set; } = "Ada Lovelace";

    public string Email { get; set; } = "ada@example.org";

    public bool IsVip { get; set; }
}

/// <summary>A line of an order.</summary>
public sealed class OrderLine
{
    public string Product { get; set; } = string.Empty;

    public int Quantity { get; set; }

    public decimal Price { get; set; }

    public bool IsFree => Price == 0;
}

/// <summary>A type the designer cannot create (no parameterless constructor).</summary>
public sealed class Invoice(string number)
{
    public string Number { get; } = number;
}

/// <summary>Upper-cases text: a MAUI value converter.</summary>
public sealed class UpperCaseConverter : Microsoft.Maui.Controls.IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value?.ToString()?.ToUpperInvariant();

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value;
}
