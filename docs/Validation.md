# Verification record

The initial build used .NET SDK 10.0.405 on Linux x64 and targeted Windows x64. The database checks used a disposable PostgreSQL 17.6 instance bound to loopback. These checks establish build and protocol behavior. They do not certify the Windows runtime or production readiness.

| Check | Result | Coverage |
| --- | --- | --- |
| Release build | Passed | Five projects, zero warnings and zero errors |
| Automated .NET tests | 28 passed | Real loopback TCP and TLS, pin and secret rejection, consent, cancellation, one-time redemption, expiration, malformed messages, framing, bidirectional payload transport, input validation and coordinate mapping |
| Host-side view-only enforcement | Passed | A separate TLS client ignores the grant and sends a control message. The host rejects it before invoking input handling |
| PostgreSQL migrations | Passed | Applied 001 and 002 to a fresh database |
| Database invariants | Passed | Unauthorized edit, stale lease, incorrect owner, malformed digest, immutable history, restoration as a third version, lock release, audit events |
| Concurrent checkout | Passed | Ten separate connections and ten test principals competing for one file. Exactly one lease, one checkout event and nine conflicts |
| Windows packaging | Passed | PowerShell 7.6 parsed the three scripts and ran the cross-publish path. The self-contained PE32+ x64 GUI executable and its SHA-256 file were included in a verified zip |
| WPF startup and local installation | Pending Windows | Exercise the packaged executable and shortcut creation on an interactive Windows desktop |
| Native capture and remote input | Pending two PCs | Real images, Windows input permissions, DPI, control release, hotkey, network loss and latency need the two-PC checklist |
| Final performance targets and release | Pending | No 30–60 FPS, real ten-user capacity, internet connectivity, external hardware or production assurance claim |

The transport tests use synthetic byte payloads. They do not invoke a desktop capture or inject operating-system input. The Windows workflow includes a main-window startup and close check. A successful window startup does not replace an interactive session.

## Reproduce

```powershell
dotnet build RemoteDesk.sln -c Release
dotnet test tests/RemoteDesk.Tests -c Release --no-build
dotnet run --project tests/Database -c Release
./deployment/Publish.ps1 -CheckStartup
```

Before running the database executable, follow [Database setup](Database.md) and point it to a fresh disposable database. The startup switch requires an interactive Windows session. Save a separate copy of [the test checklist](Two-PC-test.md) for each Windows configuration tested.

## Initial package fingerprints

| File | SHA-256 |
| --- | --- |
| RemoteDesk.Desktop.exe | `ed4f0586c075bd1fd03b509a09af27b6ca29d96ba59887ccdac6bb8db6c4ef36` |
| RemoteDesk-win-x64.zip | `89edfb4578e05061dc105bd3ae2f5bd5051d95682ea3e4f55d9fc9a23432118d` |

Rebuilt artifacts can have different hashes. Check newly generated packages against their own independent release record.
