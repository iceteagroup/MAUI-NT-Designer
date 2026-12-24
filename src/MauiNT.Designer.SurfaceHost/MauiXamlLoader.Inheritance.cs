// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.CodeDom.Compiler;
using System.Globalization;
using System.Reflection;
using MauiNT.Designer.Serialization.Xaml;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Controls.Xaml;
using Microsoft.Maui.Controls.Xaml.Design;

namespace MauiNT.Designer.SurfaceHost;

/// <summary>
/// Visual inheritance: a document whose root is a class with XAML of its own (<c>&lt;local:BasePage x:Class="App.OrderPage"&gt;</c>).
/// The root's constructor loads the base XAML, and MAUI NT's loader lets an element of the document that has the name of
/// an inherited element change that one instead of creating another (docs/VISUAL-INHERITANCE.md there). Here the document
/// gets an element for each inherited one, so the designer can show, select and edit them.
/// </summary>
internal static partial class MauiXamlLoader
{
    private const BindingFlags DeclaredMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;

    // The project's MAUI NT may be one without visual inheritance: it would create a second element for each name.
    private static readonly bool SupportsInheritance =
        typeof(DesignXamlLoader).Assembly.GetType("Microsoft.Maui.Controls.Xaml.Internals.VisualInheritance") is not null;

    /// <summary>The document with the elements that its root inherits (<see cref="InheritedElements.Extend"/>).</summary>
    /// <param name="document">The document as it is saved.</param>
    /// <param name="root">An instance of the root element's type, before the document is loaded into it.</param>
    /// <returns>The extended document, or the same one when its root inherits none.</returns>
    private static XamlDocument WithInheritedElements(XamlDocument document, object root)
    {
        if (!SupportsInheritance || root is not VisualElement view || !HasXaml(root.GetType()))
        {
            return document;
        }

        var elements = new List<InheritedElement>();
        foreach ((string name, VisualElement element, FieldInfo field) in NamedElements(view))
        {
            if (NearestPublic(element.GetType()) is { } type && TypeNameIn(document.Root, type) is var (typeName, ns, declaration))
            {
                elements.Add(new InheritedElement(name, typeName, ns, field.IsPrivate, field.DeclaringType!.Name) { Declaration = declaration });
            }
        }

        return InheritedElements.Extend(document, elements);
    }

    // The elements that the XAML of the base classes names, containers before what is in them. The fields are those that
    // MAUI NT's loader takes (XamlLoader.Inheritance.cs there).
    private static List<(string Name, VisualElement Element, FieldInfo Field)> NamedElements(VisualElement root)
    {
        INameScope? scope = NameScope.GetNameScope(root);
        var fields = new Dictionary<object, (string Name, FieldInfo Field)>(ReferenceEqualityComparer.Instance);
        var names = new HashSet<string>(StringComparer.Ordinal);
        for (Type? type = root.GetType(); type is not null && type != typeof(BindableObject); type = type.BaseType)
        {
            foreach (FieldInfo field in type.GetFields(DeclaredMembers))
            {
                // A name that a derived class declares hides the one of its base class.
                if (typeof(VisualElement).IsAssignableFrom(field.FieldType) && names.Add(field.Name)
                    && field.GetValue(root) is VisualElement value && value != root
                    && (field.IsDefined(typeof(GeneratedCodeAttribute), inherit: false) || ReferenceEquals(scope?.FindByName(field.Name), value)))
                {
                    fields.TryAdd(value, (field.Name, field));
                }
            }
        }

        var found = new List<(string, VisualElement, FieldInfo)>();
        void Visit(IVisualTreeElement element)
        {
            if (fields.Remove(element, out (string Name, FieldInfo Field) named))
            {
                found.Add((named.Name, (VisualElement)element, named.Field));
            }

            foreach (IVisualTreeElement child in element.GetVisualChildren())
            {
                Visit(child);
            }
        }

        Visit(root);
        found.AddRange(fields.Select(f => (f.Value.Name, (VisualElement)f.Key, f.Value.Field))); // not in the visual tree
        return found;
    }

    // A class compiled from XAML has an InitializeComponent.
    private static bool HasXaml(Type? type)
    {
        for (; type is not null && type != typeof(BindableObject); type = type.BaseType)
        {
            if (type.IsDefined(typeof(XamlFilePathAttribute), inherit: false) || type.GetMethod("InitializeComponent", DeclaredMembers, null, Type.EmptyTypes, null) is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static Type? NearestPublic(Type? type)
    {
        while (type is not null && (!type.IsVisible || type.IsNested || type.IsGenericType))
        {
            type = type.BaseType;
        }

        return type;
    }

    // How the document writes a type: with a prefix it has (or that MAUI implies), or with a declaration on the element.
    private static (string Name, string Namespace, string? Declaration)? TypeNameIn(XamlElement root, Type type)
    {
        string? found = null;
        if (XamlNamespaces.PrefixFor(root, ns => ResolveType(ns, type.Name) == type && (found = ns) is not null) is { } known)
        {
            return (known.Length == 0 ? type.Name : $"{known}:{type.Name}", found!, null);
        }

        string clr = $"clr-namespace:{type.Namespace};assembly={type.Assembly.GetName().Name}";
        if (ResolveType(clr, type.Name) != type)
        {
            return null;
        }

        string prefix = "local";
        for (int n = 2; root.Attribute("xmlns:" + prefix) is not null; n++)
        {
            prefix = "local" + n.ToString(CultureInfo.InvariantCulture);
        }

        return ($"{prefix}:{type.Name}", clr, $"xmlns:{prefix}=\"{clr}\"");
    }
}
