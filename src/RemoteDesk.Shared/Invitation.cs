using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace RemoteDesk.Shared;

/// <summary>A single use capability. Never put the serialized value into logs.</summary>
public sealed class Invitation
{
    public IPEndPoint Endpoint { get; }
    internal byte[] Pin { get; }
    internal byte[] Secret { get; }

    internal Invitation(IPEndPoint endpoint, byte[] pin, byte[] secret)
    {
        Endpoint = endpoint;
        Pin = pin;
        Secret = secret;
    }

    public static bool IsLocal(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] is 10 or 127 || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168);
    }

    public string Export() => $"RD1|{Endpoint}|{Convert.ToBase64String(Pin)}|{Convert.ToBase64String(Secret)}";

    public static Invitation Parse(string value)
    {
        if (value.Length > 160) throw Invalid();
        var p = value.Trim().Split('|');
        if (p.Length != 4 || p[0] != "RD1" || !IPEndPoint.TryParse(p[1], out var ep)
            || ep.ToString() != p[1] || !IsLocal(ep.Address) || ep.Port < 1024)
            throw Invalid();

        var pin = Convert.FromBase64String(p[2]);
        var secret = Convert.FromBase64String(p[3]);
        if (pin.Length != 32 || secret.Length != 24) throw Invalid();
        return new Invitation(ep, pin, secret);
    }

    private static FormatException Invalid() => new("Paste a complete RemoteDesk LAN invitation.");
}

public sealed class ShareTicket : IDisposable
{
    internal X509Certificate2 Certificate { get; }
    public Invitation Invitation { get; }
    private int _used;
    private readonly TimeProvider _time;
    private readonly long _created;
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(3);

    public ShareTicket(IPEndPoint endpoint, TimeProvider? time = null)
    {
        if (!Invitation.IsLocal(endpoint.Address) || endpoint.Port < 1024)
            throw new ArgumentException("Choose a private IPv4 address and a non-privileged port.");
        _time = time ?? TimeProvider.System;
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=RemoteDesk", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));
        var now = DateTimeOffset.UtcNow;
        using var cert = request.CreateSelfSigned(now.AddMinutes(-1), now.AddHours(2));
        // Schannel needs a user key container. Dispose the imported certificate at session end.
        Certificate = X509CertificateLoader.LoadPkcs12(cert.Export(X509ContentType.Pfx), null);
        Invitation = new(endpoint, Certificate.GetCertHash(HashAlgorithmName.SHA256), RandomNumberGenerator.GetBytes(24));
        _created = _time.GetTimestamp();
    }

    internal bool Redeem(ReadOnlySpan<byte> secret) =>
        _time.GetElapsedTime(_created) < Lifetime
        && CryptographicOperations.FixedTimeEquals(secret, Invitation.Secret)
        && Interlocked.Exchange(ref _used, 1) == 0;

    public void Dispose()
    {
        Interlocked.Exchange(ref _used, 1);
        CryptographicOperations.ZeroMemory(Invitation.Secret);
        Certificate.Dispose();
    }
}
