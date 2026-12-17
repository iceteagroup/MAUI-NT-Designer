// Copyright (c) Ice Tea Group LLC.
// Licensed under the MIT license.

using MauiNT.Designer.Server.Editing;

namespace MauiNT.Designer.Server.Tests.Editing;

/// <summary>A new handler's sender is plain <c>object</c>; one already written with <c>object?</c> is reused.</summary>
public sealed class CodeBehindTests
{
    private const string Code = """
        namespace App;

        public partial class MainPage : ContentPage
        {
            public MainPage()
            {
                InitializeComponent();
            }
        }
        """;

    [Fact]
    public void TheSenderIsPlainObject_AndAHandlerWrittenWithObjectQuestionMarkIsReused()
    {
        string[] parameters = ["object sender", "System.EventArgs e"];
        Assert.Contains("private void OnOk(object sender, System.EventArgs e)", CodeBehind.AddHandler(Code, "App.MainPage", "OnOk", parameters).NewText, StringComparison.Ordinal);

        string withHandler = Code.Replace("    }\n}", "    }\n\n    private void OnOk(object? sender, EventArgs e)\n    {\n    }\n}", StringComparison.Ordinal);
        Assert.Contains("OnOk(object? sender", withHandler, StringComparison.Ordinal);
        HandlerResult reused = CodeBehind.AddHandler(withHandler, "App.MainPage", "OnOk", parameters);
        Assert.Null(reused.Edit);
        Assert.Equal(withHandler, reused.NewText);
    }
}
