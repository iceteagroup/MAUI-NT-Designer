namespace MauiNtApp;

public partial class App : Application
{
	public App() => InitializeComponent();

	protected override Window CreateWindow(IActivationState? activationState) =>
		new(new AppShell()) { Title = "MAUI NT App", Width = 800, Height = 600 };
}
