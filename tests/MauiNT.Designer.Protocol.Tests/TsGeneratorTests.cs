// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.ProtocolTsGen;

namespace MauiNT.Designer.Protocol.Tests;

public sealed class TsGeneratorTests
{
    [Fact]
    public void GeneratedTypeScriptIsUpToDate()
    {
        string path = Path.Combine(Golden.RepoRoot, "shared", "protocol-ts", "src", "protocol.ts");
        Assert.True(
            File.ReadAllText(path) == TsGenerator.Generate(),
            "shared/protocol-ts/src/protocol.ts is out of date. Run: dotnet run --project tools/MauiNT.Designer.ProtocolTsGen -- shared/protocol-ts/src/protocol.ts");
    }

    [Fact]
    public void OutputNamesNoCSharpNamespace()
    {
        // shared/ must be byte-identical across the WinForms and WPF designers.
        string ts = TsGenerator.Generate();
        Assert.DoesNotContain("MauiNT", ts, StringComparison.Ordinal);
        Assert.DoesNotContain("WinFormsNT", ts, StringComparison.Ordinal);
    }
}
