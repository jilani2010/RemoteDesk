# Architecture and delivery sequence

## Current boundary

The first milestone keeps capture, consent and input together in the logged-in Windows session. The same WPF process can be a host or a viewer, one session at a time. There is no system service or background listener. The PostgreSQL migrations are an independently testable design for future management functions.

```mermaid
sequenceDiagram
    participant A as Host PC
    participant U as Host user
    participant B as Viewer PC
    U->>A: Choose display and create invitation
    A-->>U: Private endpoint, certificate pin, one-time secret
    U-->>B: Send privately to trusted operator
    B->>A: TLS connection and pinned certificate check
    B->>A: Version, secret and claimed device ID
    A->>U: Request local decision
    alt Denied or expired
        A-->>B: Deny or disconnect
    else Approved
        A-->>B: View or control grant
        A-->>U: Show sharing bar
        A->>B: JPEG video frames
        opt Control granted
            B->>A: Ordered mouse and keyboard events
        end
        B->>A: Periodic ping
        A-->>B: Pong with same timestamp
    end
```

### Trust and failure handling

- The host binds only the selected private IPv4 address on TCP 47631. A fresh RSA certificate and a 24-byte random secret are created per invitation. The pin checks the SHA-256 digest of the exact certificate before the client sends the secret. The operating system negotiates TLS. The application rejects sessions below TLS 1.2 and disables renegotiation and resumption.
- Deliver the full invitation privately and authenticate the person separately. Anyone with the invitation can request a session. The remote IP and a self-asserted per-profile UUID help identify the request. The local user makes the authorization decision. There is no user directory or managed device attestation yet.
- Inbound attempts consume the one-attempt listener. The secret is compared in fixed time, expires after three minutes and can be redeemed once. The host grants view-only or control for up to 30 minutes. Decline is the default. A network failure never triggers a machine restart.
- Capture starts only after approval. The share bar is topmost on the primary display, can be dragged, and stops the session when closed. The host registers Ctrl+Alt+Shift+Q while sharing and indicates if registration fails. The viewer can also disconnect.
- Graphics Capture targets the chosen monitor handle. A two-frame D3D11 pool and a paced reader with one encoder and a single serial writer prevent unbounded frame queues. The viewer decodes JPEGs with a 1920 × 1080 bound and awaits the WPF dispatcher. A 256-event bounded input channel closes on overload.
- Input events are accepted on control sessions only. The agent revalidates codes and maps normalized positions into the selected region of the Windows virtual desktop. Keyboard input follows global focus. A monitor bounds pointer movement, not access to applications. Remote control has the interactive user's authority. Never give it to an untrusted party.
- Cancellation on lock or session switch, suspend, a display change, idle transport timeout, disconnect or expiry tears down the session. On cleanup the agent attempts to release held keys and buttons. Windows may block input directed at higher-integrity applications. There is no elevation fallback.
- The log records locally generated event names and exception types. Neither credentials nor captured content are logged. The local device UUID is an identifier only. Clipboard history and any private message used to transmit an invitation remain under the user's control.

## Protocol RD1

An invitation is the literal RD1, canonical IPv4 endpoint, Base64 certificate pin and Base64 secret joined with vertical bars. No hostname lookup is involved. Loopback is supported by the protocol tests and excluded from the host UI. The TLS record stream carries a one-byte message kind and a signed big-endian four-byte payload length, then exactly that many bytes. Unknown kinds and illegal sizes fail before allocating the payload.

| ID | Direction | Payload |
| --- | --- | --- |
| 1 | Viewer to host, once | 41 bytes. Version 1, 24 secret bytes, then 16 bytes in .NET Guid.ToByteArray order |
| 2 | Host to viewer, once | 0 for denial, 1 for viewing, 2 for control |
| 3 | Host to viewer | One JPEG, 4 bytes to 6 MiB |
| 4 | Viewer to host, control only | Nine bytes. Action, X and Y as unsigned 16-bit values, signed 32-bit value. Big-endian integers |
| 5, 6 | Viewer ping, host pong | Eight-byte big-endian viewer timestamp from Stopwatch. The host echoes the same bytes |

Control kinds 0 through 8 are move, left down, left up, right down, right up, wheel, key down, key up and release all. Coordinates span 0–65535. The value is zero except for wheel delta or virtual-key code. The controller sends a ping immediately and every two seconds. Each read has a twelve-second deadline and a write has ten seconds. Approval has a separate 45-second limit. Closing the encrypted transport ends the session. A new incompatible protocol must use a new invitation version with explicit negotiation. Do not reinterpret RD1 fields.

## Next phases and acceptance gates

| Phase | Planned boundary | Gate before expansion |
| --- | --- | --- |
| 1 | Current attended LAN client and database design | Pass the two-PC checklist on actual Windows displays, record measurements and review input safety |
| 2 | ASP.NET Core Identity, short-lived authorization, SignalR signalling and WebRTC media with TURN fallback | Confirm peer identity, consent, DTLS-SRTP, H.264 negotiation, authorization failures and relay behavior across separate networks |
| 3 | Registered devices, assignments, health and user dashboard | Validate ten authenticated users, least privilege, inventory visibility and loss of connectivity |
| 4 | Windows service for registration and heartbeat, authenticated local IPC to a user-session companion | Demonstrate restart, backoff and reconnection. Never let a service capture an unapproved desktop |
| 5 | Independently powered controller with separately authenticated heartbeat and isolated switch interface | Distinguish network, agent, OS and power loss in a test rig. Require corroborated evidence and an authorized expiring command for disruptive actions |
| 6 | Private PiKVM-compatible gateway with HDMI capture and USB HID | Observe a real boot and BIOS, confirm independent access and access logging over a management VPN |
| 7 | Authorized PDM API, immutable object store and project explorer | Test competing edits, digest verification, lease expiry, restoration, audit, review and release |
| 8 | SolidWorks add-in with assembly reference graph and versioned dependency sets | Verify missing and changed components against licensed SolidWorks installations |
| 9 | Drive OAuth, external secret storage, idempotent outbox and binary verification | Exercise retries, conflicts, duplicate handling, failed sync and recovery from backup |
| 10 | Signed packages, monitoring, recovery drills and release approval | Document performance, security review, hardware validation and user acceptance |

Do not expose management interfaces to the public network. No physical controller or electrical design has been commissioned in this milestone.

## Implementation references

- [Microsoft Windows Graphics Capture](https://learn.microsoft.com/windows/apps/develop/media-authoring-processing/screen-capture)
- [CreateForMonitor interop](https://learn.microsoft.com/windows/win32/api/windows.graphics.capture.interop/nf-windows-graphics-capture-interop-igraphicscaptureiteminterop-createformonitor)
- [Windows SendInput](https://learn.microsoft.com/windows/win32/api/winuser/nf-winuser-sendinput)
- [.NET SslStream guidance](https://learn.microsoft.com/dotnet/core/extensions/sslstream-best-practices)
