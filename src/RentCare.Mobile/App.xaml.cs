namespace RentCare.Mobile;

public partial class App : Microsoft.Maui.Controls.Application
{
	public App()
	{
		InitializeComponent();
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		// On Windows the app opens in a phone-sized window so the mobile layout is shown as on a device.
		return new Window(new MainPage()) { Title = "RentCare", Width = 420, Height = 880 };
	}
}
