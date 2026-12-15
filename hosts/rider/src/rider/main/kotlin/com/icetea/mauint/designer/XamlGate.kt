// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

package com.icetea.mauint.designer

import java.io.File

/**
 * Which `.xaml` files get the designer tab (M7): MAUI XAML (the root element in MAUI's namespace) of a MAUI NT project,
 * or of no project (the server opens it standalone). WPF and WinUI XAML stays with their designers (the WPF NT
 * Designer's among them), and a stock MAUI project's XAML with Rider's own MAUI support. The rules of
 * hosts/common/MauiNtProjects.cs (and VS Code's src/projects.ts).
 */
object XamlGate {
    const val MAUI_NAMESPACE = "http://schemas.microsoft.com/dotnet/2021/maui"

    /** MAUI's global XAML namespace (a root element in it, or with no default namespace at all: MAUI's implicit xmlns). */
    const val MAUI_GLOBAL_NAMESPACE = "http://schemas.microsoft.com/dotnet/maui/global"
    private val propsUseMauiNt = Regex(
        "<UseMauiNt(?:\\s[^>]*)?>\\s*true\\s*</UseMauiNt>|<Import\\s[^>]*MauiNt[^>]*>|Include\\s*=\\s*[\"'](MauiNt|(IceTeaGroup\\.)?MAUI-NT)|Sdk\\s*=\\s*[\"'](IceTeaGroup\\.)?MAUI-NT",
        RegexOption.IGNORE_CASE)
    private val objFolder = Regex("<(MSBuildProjectExtensionsPath|BaseIntermediateOutputPath)(?:\\s[^>]*)?>([^<]*)</\\1>", RegexOption.IGNORE_CASE)
    private val comments = Regex("<!--.*?-->", RegexOption.DOT_MATCHES_ALL)
    private val rootTag = Regex("<(?![?!])([\\w.:-]+)((?:[^>\"']|\"[^\"]*\"|'[^']*')*)>?")
    private val xmlns = Regex("xmlns(?::([\\w.-]+))?\\s*=\\s*(?:\"([^\"]*)\"|'([^']*)')")

    /**
     * Whether a project uses MAUI NT, from its project file's text and its restore's assets (or null): it does not set
     * UseWPF, and it names MAUI NT outside comments (the IceTeaGroup.MAUI-NT SDK or package, or MAUI-NT, its id before, the MauiNt packages, MAUI NT's props,
     * UseMauiNt), or its restore does.
     */
    fun designable(projectText: String, assets: String? = null): Boolean {
        val text = comments.replace(projectText, "")
        if (Regex("<UseWPF>\\s*true\\s*</UseWPF>", RegexOption.IGNORE_CASE).containsMatchIn(text)) return false
        return Regex("MauiNt|MAUI-NT", RegexOption.IGNORE_CASE).containsMatchIn(text) ||
            (assets != null && Regex("\"(MauiNt|(IceTeaGroup\\.)?MAUI-NT)", RegexOption.IGNORE_CASE).containsMatchIn(assets))
    }

    /**
     * Whether a XAML text is MAUI XAML: its root element is in MAUI's namespace or MAUI's global one (the default one, or
     * its prefix's), or it has no prefix and no default namespace (MAUI's implicit xmlns).
     */
    fun isMauiXaml(text: String): Boolean {
        val root = rootTag.find(comments.replace(text, "")) ?: return false
        val name = root.groupValues[1]
        val prefix = if (':' in name) name.substringBefore(':') else ""
        for (declared in xmlns.findAll(root.groupValues[2])) {
            if (declared.groupValues[1] == prefix) {
                val uri = declared.groups[2]?.value ?: declared.groups[3]?.value
                return uri == MAUI_NAMESPACE || uri == MAUI_GLOBAL_NAMESPACE
            }
        }
        // No declaration of the root's namespace: MAUI's implicit xmlns (the global namespace) for an unprefixed root.
        return prefix.isEmpty()
    }

    /** The nearest project file (`*.csproj`; MAUI has no Visual Basic) at or above a file's folder, the first by name; or null. */
    fun projectOf(path: String): File? {
        var dir = File(path).absoluteFile.parentFile
        while (dir != null) {
            dir.listFiles { f -> f.isFile && f.extension.equals("csproj", ignoreCase = true) }?.minByOrNull { it.name }?.let { return it }
            dir = dir.parentFile
        }
        return null
    }

    /** The nearest Directory.Build.props at or above a project's folder (MSBuild imports that one), or null. */
    fun buildProps(project: File): File? {
        var dir = project.absoluteFile.parentFile
        while (dir != null) {
            dir.resolve("Directory.Build.props").takeIf { it.isFile }?.let { return it }
            dir = dir.parentFile
        }
        return null
    }

    /**
     * The project's restore assets (`project.assets.json`): in an obj folder the project or its Directory.Build.props
     * names (MSBuildProjectExtensionsPath, BaseIntermediateOutputPath), in `obj/` beside it, or in an artifacts folder
     * above it (UseArtifactsOutput: `artifacts/obj/<project>/`); null when there is none.
     */
    fun assetsFile(project: File): File? {
        val dir = project.absoluteFile.parentFile ?: return null
        val name = project.nameWithoutExtension
        val candidates = mutableListOf<File>()
        for (file in listOfNotNull(project, buildProps(project))) {
            val text = runCatching { comments.replace(file.readText(), "") }.getOrDefault("")
            for (declared in objFolder.findAll(text)) {
                // MSBuild accepts either separator in a path: a Windows-written value names the same folder on Linux and macOS.
                val value = declared.groupValues[2].trim()
                    .replace('\\', '/')
                    .replace("\$(MSBuildProjectName)", name)
                    .replace("\$(MSBuildProjectDirectory)", dir.path)
                    .replace("\$(MSBuildThisFileDirectory)", file.absoluteFile.parent + File.separator)
                if (value.isNotEmpty() && !value.contains("\$(")) {
                    candidates.add(File(dir.resolve(value).toPath().normalize().toFile(), "project.assets.json"))
                }
            }
        }
        candidates.add(dir.resolve("obj/project.assets.json"))
        var folder: File? = dir
        while (folder != null) {
            candidates.add(folder.resolve("artifacts/obj/$name/project.assets.json"))
            folder = folder.parentFile
        }
        return candidates.firstOrNull { it.isFile }
    }

    /** The last change of a project, its Directory.Build.props and its restore's assets: answers keep until it changes. */
    fun projectStamp(project: File): Long =
        listOfNotNull(project, buildProps(project), assetsFile(project)).maxOf { it.lastModified() }

    /** Whether a project file uses MAUI NT ([designable], with its restore's assets and its Directory.Build.props). */
    fun mauiNtProjectFile(project: File): Boolean = runCatching {
        var text = project.readText()
        val props = buildProps(project)?.let { runCatching { comments.replace(it.readText(), "") }.getOrDefault("") }
        if (props != null && propsUseMauiNt.containsMatchIn(props)) text += "\n<!-- Directory.Build.props --><UseMauiNt>true</UseMauiNt>"
        designable(text, assetsFile(project)?.readText())
    }.getOrDefault(false)

    // Project file to (its, its props' and its restore's last change, the answer): accept() runs often, the project seldom changes.
    private val answers = java.util.concurrent.ConcurrentHashMap<String, Pair<Long, Boolean>>()

    private fun mauiNtProject(project: File): Boolean {
        val stamp = projectStamp(project)
        answers[project.path]?.let { (at, answer) -> if (at == stamp) return answer }
        val answer = mauiNtProjectFile(project)
        answers[project.path] = Pair(stamp, answer)
        return answer
    }

    /** Whether the designer tab is offered for a XAML file: MAUI XAML of a MAUI NT project or of no project. */
    fun claims(path: String): Boolean {
        val head = runCatching {
            File(path).inputStream().use { input -> String(input.readNBytes(8192), Charsets.UTF_8) }
        }.getOrNull() ?: return false
        if (!isMauiXaml(head)) return false
        val project = projectOf(path) ?: return true
        return mauiNtProject(project)
    }

    // XAML file to (its and its project's last change, the answer), for the file icons asked for on the UI thread.
    private val files = java.util.concurrent.ConcurrentHashMap<String, Pair<Long, Boolean>>()

    /** [claims], kept until the file, its project, the project's Directory.Build.props or its restore changes. */
    fun claimsCached(path: String): Boolean {
        val file = File(path)
        val stamp = maxOf(file.lastModified(), projectOf(path)?.let { projectStamp(it) } ?: 0L)
        files[path]?.let { (at, answer) -> if (at == stamp) return answer }
        val answer = claims(path)
        files[path] = Pair(stamp, answer)
        return answer
    }
}
