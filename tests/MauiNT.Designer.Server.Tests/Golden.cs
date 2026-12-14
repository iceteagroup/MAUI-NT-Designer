// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using System.Reflection;

namespace MauiNT.Designer.Server.Tests;

/// <summary>Golden files under shared/protocol-ts/fixtures (MAUINT_UPDATE_GOLDEN=1 rewrites them).</summary>
internal static class Golden
{
    public static readonly string RepoRoot = typeof(Golden).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().Single(a => a.Key == "RepoRoot").Value!;

    public static void Check(string relativePath, byte[] actual)
    {
        string path = Path.Combine(RepoRoot, "shared", "protocol-ts", "fixtures", relativePath);
        if (Environment.GetEnvironmentVariable("MAUINT_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, actual);
            return;
        }

        Assert.True(File.Exists(path), $"Golden file {relativePath} is missing. Run the tests with MAUINT_UPDATE_GOLDEN=1 to create it.");
        Assert.True(File.ReadAllBytes(path).AsSpan().SequenceEqual(actual), $"{relativePath} differs from the golden file.");
    }
}
