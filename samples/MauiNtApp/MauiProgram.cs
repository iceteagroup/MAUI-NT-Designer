namespace MauiNtApp;

// A plain MAUI app: MAUI NT's build generates the entry point (Main) that runs CreateMauiApp on the NT platform layer.
public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();
		builder.UseMauiApp<App>();
		return builder.Build();
	}
}
