namespace MauiNtApp;

public partial class MainPage : ContentPage
{
	public MainPage() => InitializeComponent();

	void OnRefresh(object? sender, EventArgs e) => Summary.Text = $"Refreshed at {DateTime.Now:t}.";
}
