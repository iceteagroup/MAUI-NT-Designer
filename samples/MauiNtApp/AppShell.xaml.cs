namespace MauiNtApp;

public partial class AppShell : Shell
{
	public AppShell() => InitializeComponent();

	void OnRefresh(object? sender, EventArgs e) => FlyoutIsPresented = false;
}
