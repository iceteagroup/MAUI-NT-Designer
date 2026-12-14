// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

package com.icetea.mauint.designer

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class FileIconsTest {
    private val files = setOf("MainPage.xaml", "MainPage.xaml.cs", "AppShell.xaml", "AppShell.xaml.cs", "App.xaml", "App.xaml.cs", "Styles.xaml", "Loose.xaml.cs")
    private fun kind(name: String) = XamlViews.kind(name) { it in files }

    @Test
    fun viewsAndTheirCodeBehindGetTheMark() {
        assertEquals(XamlViews.Kind.View, kind("MainPage.xaml"))
        assertEquals(XamlViews.Kind.CodeBehind, kind("MainPage.xaml.cs"))
        assertEquals(XamlViews.Kind.View, kind("AppShell.xaml"))
    }

    @Test
    fun theApplicationAndResourceDictionariesDoNot() {
        assertNull(kind("App.xaml"))
        assertNull(kind("App.xaml.cs"))
        assertNull(kind("Styles.xaml"))
        assertNull(kind("Loose.xaml.cs"))
    }

    /** MAUI has no Visual Basic: a .xaml.vb is not a code-behind. */
    @Test
    fun visualBasicFilesDoNot() {
        val vb = setOf("MainPage.xaml", "MainPage.xaml.vb")
        fun kind(name: String) = XamlViews.kind(name) { it in vb }
        assertNull(kind("MainPage.xaml"))
        assertNull(kind("MainPage.xaml.vb"))
    }
}
