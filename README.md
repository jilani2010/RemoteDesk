# RemoteDesk

**Phase 1 | Windows 10 (build 19041+) and Windows 11 | x64 | .NET 10**

RemoteDesk lets a person at a Windows workstation invite a trusted colleague on the same private network to see one monitor or control the interactive desktop. Both people run the same application. The first milestone includes the desktop client, its interactive agent, the LAN protocol, and an initial PostgreSQL design for the wider platform.

**Validation status:** cross-compiled on Linux. Automated protocol and database tests pass. A two-PC Windows trial is still required. This is an unsigned engineering prototype. Keep it off public networks and away from sensitive systems.

## Try it on two computers

1. Extract the Windows package on both computers. Run **RemoteDesk.Desktop.exe** as a regular user. The self-contained package includes the .NET runtime. No server or database is needed for LAN sessions.
2. On the host, close private windows, select a private IPv4 address, a display and a stream limit. Click **Create invitation**. Allow the application on the trusted private network only if Windows asks. The host listens on TCP 47631 while waiting.
3. Use **Copy invitation** and send it privately to the intended operator. It expires after three minutes. Confirm each other's identity over a trusted channel. Treat clipboard history and synced clipboards as potentially accessible to others.
4. On the other PC, paste the invitation and choose **Request connection**. On the host, first try **Allow viewing only**. A new invitation is required for control. Decline any unexpected request.
5. End with **Stop sharing** or **Disconnect**. The host also has a stop shortcut if displayed. The viewer can use F11 for full screen. Each session expires after 30 minutes.

Use [the two-PC checklist](docs/Two-PC-test.md) before wider trials. The package includes a copy of that checklist. To install an optional per-user shortcut, run `./Install.ps1` from the extracted package in a trusted PowerShell session. Close the app and run `./Uninstall.ps1` to remove the installed files. This leaves the device ID and logs in the user profile. No startup task, service or firewall rule is installed.

## Build from source

Install the .NET 10 SDK. For Visual Studio, use a release with .NET 10 support and the .NET desktop development workload. Open `RemoteDesk.sln` and select `RemoteDesk.Desktop` as the startup project. Or run these commands at the project root.

```powershell
dotnet build RemoteDesk.sln -c Release
dotnet test tests/RemoteDesk.Tests -c Release
dotnet run --project src/RemoteDesk.Desktop -c Release
```

To make a self-contained Windows zip and check that the WPF main window opens and closes on Windows, run the following command.

```powershell
./deployment/Publish.ps1 -CheckStartup
```

The output is `artifacts/RemoteDesk-win-x64.zip`. Omit the switch for cross-publishing. The installer verifies the executable against the included digest to detect corruption. The digest does not establish publisher identity. Build from reviewed source for assurance.

## What's implemented

| Component | Scope |
| --- | --- |
| Desktop | WPF, device ID per Windows user profile, live machine and network information, monitor picker, explicit consent, persistent sharing indicator, full-screen viewer, measured FPS and round-trip time |
| Agent | Windows Graphics Capture, D3D11, JPEG frames at up to 1280 × 720 or 1920 × 1080, mouse, wheel, keyboard, release of held input and cancellation on session or display changes |
| Shared | Versioned binary protocol over TLS, pinned host certificate, random one-time invitations, enforced view-only mode, time limits, heartbeat, input validation |
| Database | Two PostgreSQL migrations, permissions and device relationships, session and recovery data, immutable file versions, transactional check-out, check-in, restoration and audit tests |

### Limits and next milestone

The viewer uses a direct LAN connection and JPEGs paced at roughly 15 capture attempts per second. Actual frame rate and latency depend on the workstations and network. The 30–60 FPS H.264 goal remains unverified. Control acts in the host's current desktop session, including the focused application on another display. Some system shortcuts remain local. Protected content, UAC prompts, the sign-in desktop, and pre-boot screens are outside this mode.

The central ASP.NET Core service, managed identity, WebRTC and internet connectivity, automatic recovery, unattended access, file transfer, PDM application, SolidWorks, Drive synchronization, hardware and KVM belong to subsequent phases. Database structures for these features are preparatory. The desktop has no direct database access.

## Engineering references

- [System boundaries, protocol and roadmap](docs/Architecture.md)
- [Migrations and database validation](docs/Database.md)
- [Two-PC test, safety checks and troubleshooting](docs/Two-PC-test.md)
- [Verification record](docs/Validation.md)
