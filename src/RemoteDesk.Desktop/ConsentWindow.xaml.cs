using System.Windows;
using RemoteDesk.Agent;
using RemoteDesk.Shared;

namespace RemoteDesk.Desktop;

public partial class ConsentWindow : Window
{
    public Access Decision { get; private set; } = Access.Denied;

    public ConsentWindow(Request request, Display display)
    {
        InitializeComponent();
        Target.Text = display.ToString();
        Peer.Text = $"From {request.Address}\nClaimed device {request.ClaimedDeviceId}";
    }

    private void View(object sender, RoutedEventArgs e) { Decision = Access.View; Close(); }
    private void Control(object sender, RoutedEventArgs e) { Decision = Access.Control; Close(); }
    private void Decline(object sender, RoutedEventArgs e) => Close();
}
