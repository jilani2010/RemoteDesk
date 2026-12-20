using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Threading.Channels;
using RemoteDesk.Shared;
using Xunit;

namespace RemoteDesk.Tests;

public sealed class SessionTests : IDisposable
{
    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new(TimeSpan.FromSeconds(15));
    private readonly ShareTicket _ticket;
    private readonly Guid _device = Guid.NewGuid();
    private readonly Invitation _invite;

    public SessionTests()
    {
        _listener.Start();
        _ticket = new((IPEndPoint)_listener.LocalEndpoint);
        _invite = Invitation.Parse(_ticket.Invitation.Export());
    }

    private async Task<Session> Accept(Access access, Action? prompted = null)
    {
        var client = await _listener.AcceptTcpClientAsync(_stop.Token);
        return await Session.AcceptAsync(client, _ticket, (request, _) =>
        {
            prompted?.Invoke();
            Assert.Equal(_device, request.ClaimedDeviceId);
            Assert.Equal(IPAddress.Loopback, request.Address);
            return Task.FromResult(access);
        }, _stop.Token);
    }

    private static async IAsyncEnumerable<byte[]> Frames([EnumeratorCancellation] CancellationToken ct = default)
    {
        yield return [1, 2, 3, 4];
        await Task.Delay(Timeout.Infinite, ct);
    }

    [Fact]
    public async Task ApprovedDuplexSessionRelaysFramesAndInputAndMeasuresLatency()
    {
        var accept = Accept(Access.Control);
        using var viewer = await Session.JoinAsync(_invite, _device, _stop.Token);
        using var host = await accept;
        var queue = Channel.CreateBounded<ControlEvent>(4);
        var received = new TaskCompletionSource<ControlEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var shown = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var ping = new TaskCompletionSource<TimeSpan>(TaskCreationOptions.RunContinuationsAsynchronously);
        var share = host.ShareAsync(Frames(), item => received.TrySetResult(item), _stop.Token);
        var view = viewer.ViewAsync(queue.Reader, data => { shown.TrySetResult(data); return Task.CompletedTask; },
            t => ping.TrySetResult(t), _stop.Token);
        var click = new ControlEvent(ActionKind.LeftDown, 42, 96);
        await queue.Writer.WriteAsync(click, _stop.Token);
        Assert.Equal(click, await received.Task.WaitAsync(_stop.Token));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, await shown.Task.WaitAsync(_stop.Token));
        Assert.True(await ping.Task.WaitAsync(_stop.Token) > TimeSpan.Zero);
        await _stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => share);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => view);
    }

    [Fact]
    public async Task ViewOnlyRejectsControls()
    {
        var accept = Accept(Access.View);
        using var viewer = await Session.JoinAsync(_invite, _device, _stop.Token);
        using var host = await accept;
        Assert.Equal(Access.View, host.Access);
        var queue = Channel.CreateBounded<ControlEvent>(1);
        queue.Writer.TryWrite(new(ActionKind.KeyDown, Value: 65));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            viewer.ViewAsync(queue.Reader, _ => Task.CompletedTask, _ => { }, _stop.Token));
    }

    [Fact]
    public async Task DeniedRequestsNeverOpenAndCannotBeReplayed()
    {
        var accept = Accept(Access.Denied);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Session.JoinAsync(_invite, _device, _stop.Token));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => accept);
        Assert.False(_ticket.Redeem(_invite.Secret));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BadPinOrSecretCannotTriggerPrompt(bool tamperPin)
    {
        (tamperPin ? _invite.Pin : _invite.Secret)[0] ^= 1;
        var prompted = false;
        var accept = Accept(Access.Control, () => prompted = true);
        var failure = await Record.ExceptionAsync(() => Session.JoinAsync(_invite, _device, _stop.Token));
        Assert.NotNull(failure);
        Assert.NotNull(await Record.ExceptionAsync(() => accept));
        Assert.False(_stop.IsCancellationRequested);
        Assert.False(prompted);
    }

    public void Dispose()
    {
        _listener.Stop();
        _stop.Dispose();
        _ticket.Dispose();
    }
}
