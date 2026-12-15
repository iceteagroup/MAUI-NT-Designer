// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

package com.icetea.mauint.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.nio.file.Files

/** M7: the rules of hosts/common/MauiNtProjects.cs (MauiNtProjectsTests in tests/MauiNT.Designer.Server.Tests). */
class XamlGateTest {
    private val maui = "xmlns=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns:x=\"http://schemas.microsoft.com/winfx/2009/xaml\""
    private val wpf = "xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\""

    @Test
    fun mauiNtProjectsAreDesigned() {
        assertTrue(XamlGate.designable("<Project Sdk=\"MAUI-NT/0.1.0-preview.1\"></Project>"))
        assertTrue(XamlGate.designable("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"MAUI-NT\" Version=\"0.1.0\" /></ItemGroup></Project>"))
        assertTrue(XamlGate.designable("<Project><PropertyGroup><UseMauiNt>true</UseMauiNt></PropertyGroup></Project>"))
        assertTrue(XamlGate.designable("<Project><Import Project=\"\$(MauiNtRoot)/samples/MauiNt.Sample.props\" /></Project>"))
        assertTrue(XamlGate.designable("<Project Sdk=\"Microsoft.NET.Sdk\"></Project>", "{\"libraries\":{\"MAUI-NT/0.1.0\":{}}}"))
        // The package id since the IceTeaGroup.* prefix (the old MAUI-NT above is still recognized).
        assertTrue(XamlGate.designable("<Project Sdk=\"IceTeaGroup.MAUI-NT/1.0.0-preview.1\"></Project>"))
        assertTrue(XamlGate.designable("<Project Sdk=\"Microsoft.NET.Sdk\"><ItemGroup><PackageReference Include=\"IceTeaGroup.MAUI-NT\" Version=\"1.0.0\" /></ItemGroup></Project>"))
        assertTrue(XamlGate.designable("<Project Sdk=\"Microsoft.NET.Sdk\"></Project>", "{\"libraries\":{\"IceTeaGroup.MAUI-NT/1.0.0\":{}}}"))
    }

    @Test
    fun stockMauiWpfNtWinUiAndWpfProjectsAreNot() {
        assertFalse(XamlGate.designable("<Project><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>", "{\"libraries\":{\"Microsoft.Maui.Controls/10.0.0\":{}}}"))
        assertFalse(XamlGate.designable("<Project><ItemGroup><PackageReference Include=\"WpfNt\" /></ItemGroup></Project>"))
        assertFalse(XamlGate.designable("<Project><PropertyGroup><UseWinUI>True</UseWinUI></PropertyGroup></Project>"))
        assertFalse(XamlGate.designable("<Project Sdk=\"MAUI-NT/0.1.0\"><PropertyGroup><UseWPF>true</UseWPF></PropertyGroup></Project>"))
        assertFalse(XamlGate.designable("<Project Sdk=\"Microsoft.NET.Sdk\"><!-- not MauiNt yet --></Project>"))
    }

    @Test
    fun mauiXamlIsToldByItsRootElementsNamespace() {
        assertTrue(XamlGate.isMauiXaml("<ContentPage $maui/>"))
        assertTrue(XamlGate.isMauiXaml("<?xml version=\"1.0\"?>\n<!-- <Window xmlns=\"x\"/> -->\n<Shell $maui Title=\"a > b\"/>"))
        assertTrue(XamlGate.isMauiXaml("<m:ContentView xmlns:m=\"http://schemas.microsoft.com/dotnet/2021/maui\" xmlns=\"urn:other\"/>"))
        assertFalse(XamlGate.isMauiXaml("<Window $wpf/>"))
        assertFalse(XamlGate.isMauiXaml("<Page $wpf xmlns:m=\"http://schemas.microsoft.com/dotnet/2021/maui\"/>"))
        assertFalse(XamlGate.isMauiXaml("<ContentPage xmlns=\"http://xamarin.com/schemas/2014/forms\"/>"))
        assertFalse(XamlGate.isMauiXaml("not xaml"))
        // MAUI's global namespace, and MAUI's implicit xmlns (no default namespace declared).
        assertTrue(XamlGate.isMauiXaml("<ContentPage xmlns=\"http://schemas.microsoft.com/dotnet/maui/global\"/>"))
        assertTrue(XamlGate.isMauiXaml("<ContentPage x:Class=\"App.Page\"><Label/></ContentPage>"))
        assertFalse(XamlGate.isMauiXaml("<m:ContentPage x:Class=\"App.Page\"/>"))
    }

    @Test
    fun theNearestProjectDecidesAndAFileOutsideAnyKeepsTheTab() {
        val root = Files.createTempDirectory("xamlgate").toFile()
        try {
            val views = root.resolve("App/Views").apply { mkdirs() }
            root.resolve("App/App.csproj").writeText("<Project Sdk=\"MAUI-NT/0.1.0\"></Project>")
            val page = views.resolve("MainPage.xaml").apply { writeText("<ContentPage $maui/>") }
            assertEquals("App.csproj", XamlGate.projectOf(page.path)?.name)
            assertTrue(XamlGate.claims(page.path))
            val window = views.resolve("Window.xaml").apply { writeText("<Window $wpf/>") }
            assertFalse(XamlGate.claims(window.path))

            root.resolve("Maui").mkdirs()
            root.resolve("Maui/Maui.csproj").writeText("<Project><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>")
            assertFalse(XamlGate.claims(root.resolve("Maui/Page.xaml").apply { writeText("<ContentPage $maui/>") }.path))

            val loose = root.resolve("Loose.xaml").apply { writeText("<ContentView $maui/>") }
            assertTrue(XamlGate.projectOf(loose.path) == null || XamlGate.claims(loose.path))
            assertFalse(XamlGate.claims(root.resolve("missing.xaml").path))
        } finally {
            root.deleteRecursively()
        }
    }

    @Test
    fun directoryBuildPropsAndArtifactsCount() {
        val root = Files.createTempDirectory("xamlgate-props").toFile()
        try {
            root.resolve("repo/src/App").mkdirs()
            root.resolve("repo/Directory.Build.props").writeText("<Project><PropertyGroup><UseMauiNt>true</UseMauiNt></PropertyGroup></Project>")
            val app = root.resolve("repo/src/App/App.csproj").apply { writeText("<Project Sdk=\"Microsoft.NET.Sdk\"></Project>") }
            assertTrue(XamlGate.mauiNtProjectFile(app))

            root.resolve("arts/src/Lib").mkdirs()
            root.resolve("arts/Directory.Build.props").writeText("<Project><PropertyGroup><UseArtifactsOutput>true</UseArtifactsOutput></PropertyGroup></Project>")
            val lib = root.resolve("arts/src/Lib/Lib.csproj").apply { writeText("<Project Sdk=\"Microsoft.NET.Sdk\"></Project>") }
            val page = root.resolve("arts/src/Lib/Page.xaml").apply { writeText("<ContentPage $maui/>") }
            assertFalse(XamlGate.claimsCached(page.path))
            val assets = root.resolve("arts/artifacts/obj/Lib/project.assets.json").apply {
                parentFile.mkdirs()
                writeText("{\"libraries\":{\"MauiNt.Drawn/1.0.0\":{}}}")
                setLastModified(System.currentTimeMillis() + 5000) // a later restore
            }
            assertEquals(assets.path, XamlGate.assetsFile(lib)?.path)
            // The cached answer follows the restore.
            assertTrue(XamlGate.claimsCached(page.path))

            root.resolve("mixed/Maui").mkdirs()
            root.resolve("mixed/Directory.Build.props").writeText("<Project><PropertyGroup><MauiNtRoot>../MAUI-NT</MauiNtRoot></PropertyGroup></Project>")
            assertFalse(XamlGate.mauiNtProjectFile(root.resolve("mixed/Maui/Maui.csproj").apply { writeText("<Project><PropertyGroup><UseMaui>true</UseMaui></PropertyGroup></Project>") }))

            // UseMauiNt with a condition; an obj folder written with backslashes.
            root.resolve("cond/src/App").mkdirs()
            root.resolve("cond/Directory.Build.props").writeText("<Project><PropertyGroup><UseMauiNt Condition=\"'\$(UseMauiNt)' == ''\">true</UseMauiNt><MSBuildProjectExtensionsPath>\$(MSBuildThisFileDirectory)obj\\\$(MSBuildProjectName)\\</MSBuildProjectExtensionsPath></PropertyGroup></Project>")
            val conditioned = root.resolve("cond/src/App/App.csproj").apply { writeText("<Project Sdk=\"Microsoft.NET.Sdk\"></Project>") }
            assertTrue(XamlGate.mauiNtProjectFile(conditioned))
            val declared = root.resolve("cond/obj/App/project.assets.json").apply { parentFile.mkdirs(); writeText("{}") }
            assertEquals(declared.canonicalPath, XamlGate.assetsFile(conditioned)?.canonicalPath)
        } finally {
            root.deleteRecursively()
        }
    }
}
