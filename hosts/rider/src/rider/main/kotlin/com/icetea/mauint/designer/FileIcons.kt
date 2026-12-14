// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

package com.icetea.mauint.designer

import com.intellij.ide.FileIconProvider
import com.intellij.openapi.project.Project
import com.intellij.openapi.util.IconLoader
import com.intellij.openapi.vfs.VirtualFile
import javax.swing.Icon

/** The MAUI NT icons (tools/icons/gen-icons.mjs), each with a `_dark` variant the platform picks on a dark theme. */
object MauiNTIcons {
    @JvmField val Xaml: Icon = IconLoader.getIcon("/icons/fileXaml.svg", MauiNTIcons::class.java)
    @JvmField val XamlCs: Icon = IconLoader.getIcon("/icons/fileXamlCs.svg", MauiNTIcons::class.java)
}

/**
 * The MAUI NT mark on the IDE's file views and editor tabs for XAML views: a .xaml with its .xaml.cs beside it (a
 * page, a Shell or a ContentView; App.xaml is the application, not a view), and that code-behind. Asked for often and
 * on the UI thread, so it looks at the names beside the file, then (kept until the files change) whether the view is
 * MAUI XAML of a MAUI NT project ([XamlGate]).
 */
class MauiNTFileIcons : FileIconProvider {
    override fun getIcon(file: VirtualFile, flags: Int, project: Project?): Icon? {
        if (file.isDirectory || !file.isInLocalFileSystem) return null
        // Only the views of a MAUI NT project (or of none), M7: a WPF or stock MAUI project's views keep their icons.
        return when (XamlViews.kind(file.name) { file.parent?.findChild(it) != null }) {
            XamlViews.Kind.View -> MauiNTIcons.Xaml.takeIf { XamlGate.claimsCached(file.path) }
            XamlViews.Kind.CodeBehind -> MauiNTIcons.XamlCs.takeIf { XamlGate.claimsCached(file.path.dropLast(3)) }
            null -> null
        }
    }
}

/** Which XAML view file a name is, from the names beside it (testable without the IDE). */
object XamlViews {
    enum class Kind { View, CodeBehind }

    private val applications = setOf("app.xaml", "app.xaml.cs")

    fun kind(name: String, exists: (String) -> Boolean): Kind? {
        val lower = name.lowercase()
        return when {
            lower in applications -> null
            lower.endsWith(".xaml") -> if (exists("$name.cs")) Kind.View else null
            lower.endsWith(".xaml.cs") -> if (exists(name.dropLast(3))) Kind.CodeBehind else null
            else -> null
        }
    }
}
