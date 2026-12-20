using System.ComponentModel;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using System.Windows;
using Microsoft.Win32;
using RemoteDesk.Agent;
using RemoteDesk.Shared;

namespace RemoteDesk.Desktop;

public partial class MainWindow : Window
{
    private const int Port = 47631;
    private Guid _id;
    private CancellationTokenSource? _operation;
    private bool _closing;
    private string? _copied;

    public MainWindow()
    {
        InitializeComponent();
        Machine.Text = Environment.MachineName;
        User.Text = $"{Environment.UserName}   ·   {RuntimeInformation.OSDescription}";
        try
        {
            _id = LocalState.DeviceId();
            Device.Text = _id.ToString();
            Refresh(this, new RoutedEventArgs());
        }
        catch (Exception ex)
        {
            LocalState.Log("identity_unavailable", ex);
            HostCard.IsEnabled = JoinCard.IsEnabled = false;
            Status.Text = "Cannot read or create your device ID. Check the local RemoteDesk data folder.";
        }
    }

    private void Refresh(object sender, RoutedEventArgs args)
    {
        try
        {
            var addresses = NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
                .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                .Select(u => u.Address).Where(a => Invitation.IsLocal(a) && !IPAddress.IsLoopback(a))
                .Distinct().ToArray();
            Network.ItemsSource = addresses;
            Network.SelectedIndex = 0;
            Screens.ItemsSource = Display.Enumerate();
            Screens.SelectedIndex = 0;
            InviteButton.IsEnabled = Network.SelectedItem != null && Screens.SelectedItem != null && MonitorStream.Supported;
            Status.Text = InviteButton.IsEnabled ? "Ready. No screen is being shared."
                : "Hosting requires a private IPv4 network and a supported display. Connect to your LAN and refresh.";
        }
        catch (Exception ex)
        {
            InviteButton.IsEnabled = false;
            LocalState.Log("refresh_failed", ex);
            Status.Text = "Could not list displays or network interfaces. Check Windows capture support and refresh.";
        }
    }

    private async void Invite(object sender, RoutedEventArgs e)
    {
        if (Network.SelectedItem is not IPAddress address || Screens.SelectedItem is not Display display) return;
        var height = Resolution.SelectedIndex == 0 ? 720 : 1080;
        await Operate(true, async ct =>
        {
            using var listener = new TcpListener(address, Port);
            listener.Start(1);
            using var ticket = new ShareTicket((IPEndPoint)listener.LocalEndpoint);
            Outgoing.Text = ticket.Invitation.Export();
            Status.Text = $"Waiting on {address}. You have three minutes to connect.";
            using var expiry = CancellationTokenSource.CreateLinkedTokenSource(ct);
            expiry.CancelAfter(ShareTicket.Lifetime);
            using var client = await listener.AcceptTcpClientAsync(expiry.Token);
            listener.Stop();
            Status.Text = "Verifying request…";
            using var session = await Session.AcceptAsync(client, ticket, async (request, token) =>
            {
                return await Dispatcher.InvokeAsync(() =>
                {
                    token.ThrowIfCancellationRequested();
                    ClearInvitation();
                    Status.Text = "Confirm who is connecting. The request expires in 45 seconds.";
                    var prompt = new ConsentWindow(request, display) { Owner = this };
                    using var registration = token.Register(() => Dispatcher.InvokeAsync(() =>
                    {
                        if (prompt.IsVisible) prompt.Close();
                    }));
                    prompt.ShowDialog();
                    return prompt.Decision;
                });
            }, ct);

            ct.ThrowIfCancellationRequested();
            if (!Display.Enumerate().Contains(display)) throw new InvalidOperationException("Display changed. Try again.");
            LocalState.Log(session.Access == Access.Control ? "control_approved" : "view_approved");
            var bar = new ShareBar(session.Access, display.Number, Stop);
            try
            {
                Hide();
                bar.Show();
                using var control = session.Access == Access.Control ? new DesktopInput(display) : null;
                await session.ShareAsync(MonitorStream.Capture(display, height), input => control?.Apply(input), ct);
            }
            finally { if (bar.IsVisible) bar.Close(); }
        });
    }

    private async void Join(object sender, RoutedEventArgs e)
    {
        Invitation invite;
        try { invite = Invitation.Parse(Incoming.Text); }
        catch (FormatException) { Status.Text = "Paste a complete invitation from a trusted LAN computer."; return; }
        Incoming.Clear();
        await Operate(false, async ct =>
        {
            Status.Text = $"Connecting to {invite.Endpoint.Address} and waiting for permission…";
            using var session = await Session.JoinAsync(invite, _id, ct);
            ct.ThrowIfCancellationRequested();
            var viewer = new Viewer(session.Access, invite.Endpoint.Address.ToString(), Stop);
            try
            {
                Hide();
                viewer.Show();
                LocalState.Log("viewer_open");
                await viewer.Run(session, ct);
            }
            finally { if (viewer.IsVisible) viewer.Close(); }
        });
    }

    private async Task Operate(bool host, Func<CancellationToken, Task> run)
    {
        if (_operation != null) return;
        using var cancellation = new CancellationTokenSource();
        _operation = cancellation;
        HostCard.IsEnabled = host;
        JoinCard.IsEnabled = false;
        Setup.Visibility = host ? Visibility.Collapsed : Visibility.Visible;
        Waiting.Visibility = host ? Visibility.Visible : Visibility.Collapsed;
        CancelAction.Visibility = Visibility.Visible;
        SystemEvents.SessionSwitch += SessionChanged;
        SystemEvents.DisplaySettingsChanged += DisplayChanged;
        SystemEvents.PowerModeChanged += PowerChanged;
        LocalState.Log(host ? "invite_start" : "connect_start");
        try
        {
            await run(cancellation.Token);
            Status.Text = "Session ended.";
        }
        catch (Exception ex)
        {
            LocalState.Log("session_end", ex);
            Status.Text = ex switch
            {
                OperationCanceledException when cancellation.IsCancellationRequested => "Disconnected. No screen is being shared.",
                OperationCanceledException => "Request or session timed out. Create a fresh invitation to try again.",
                AuthenticationException => "Pairing failed. Confirm the sender and request a fresh invitation.",
                UnauthorizedAccessException => "Access was declined or restricted.",
                SocketException { SocketErrorCode: SocketError.AddressAlreadyInUse } => $"Port {Port} is in use. Check for another RemoteDesk window.",
                SocketException => "Cannot connect. Check the private network, Windows Firewall and invitation.",
                EndOfStreamException => "The other computer disconnected.",
                IOException => "Connection closed or data was interrupted.",
                InvalidOperationException or TimeoutException => ex.Message,
                _ => $"Session stopped ({ex.GetType().Name}). Check Windows permissions and try again."
            };
        }
        finally
        {
            SystemEvents.SessionSwitch -= SessionChanged;
            SystemEvents.DisplaySettingsChanged -= DisplayChanged;
            SystemEvents.PowerModeChanged -= PowerChanged;
            _operation = null;
            ClearInvitation();
            HostCard.IsEnabled = JoinCard.IsEnabled = true;
            CancelAction.Visibility = Waiting.Visibility = Visibility.Collapsed;
            Setup.Visibility = Visibility.Visible;
            if (_closing) Close();
            else { Show(); Activate(); }
        }
    }

    private void Copy(object sender, RoutedEventArgs args)
    {
        try
        {
            Clipboard.SetText(Outgoing.Text);
            _copied = Outgoing.Text;
            Status.Text = "Invitation copied. Send it privately to the person you trust.";
        }
        catch (ExternalException) { Status.Text = "Clipboard busy. Select and copy the invitation manually."; }
    }

    private void ClearInvitation()
    {
        Outgoing.Clear();
        try { if (_copied != null && Clipboard.GetText() == _copied) Clipboard.Clear(); }
        catch (ExternalException ex) { LocalState.Log("clipboard_busy", ex); }
        _copied = null;
    }

    private void Stop() => _operation?.Cancel();
    private void Cancel(object sender, RoutedEventArgs args) => Stop();
    private void DisplayChanged(object? sender, EventArgs args) => Dispatcher.InvokeAsync(Stop);
    private void SessionChanged(object sender, SessionSwitchEventArgs e) => Dispatcher.InvokeAsync(Stop);
    private void PowerChanged(object sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Suspend) Dispatcher.InvokeAsync(Stop);
    }

    private void OnClosing(object? sender, CancelEventArgs args)
    {
        if (_operation == null) return;
        _closing = args.Cancel = true;
        Stop();
    }
}
