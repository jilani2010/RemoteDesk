# RemoteDesk two-PC acceptance test

Use two separate x64 Windows systems, both with a logged-in consenting user. Test on a private, isolated network with non-sensitive sample content. Record results below. Run both directions to catch differences in graphics drivers and Windows versions.

## Setup

1. Record both OS builds, GPU models, display resolutions, DPI settings and network type. Use Windows 10 build 19041 or newer, or Windows 11. Close any elevated or private windows.
2. Extract the package into a separate folder on each PC. If installing from source, follow the build instructions in README.md. Use regular user accounts. Verify the executable hash against a separately trusted build record when available.
3. Launch RemoteDesk.Desktop.exe on both PCs. Confirm each title, machine name, local user and device ID. Relaunch once and verify the ID remains stable. Two independent installations should have distinct IDs.
4. On PC A, use **Refresh**, select a private local address, select the intended monitor and choose 720p. Click **Create invitation**. If Windows Firewall prompts, allow the program only on the trusted private network. Have IT limit inbound TCP 47631 to the peer or local subnet if needed. Never forward this port from a router.
5. Share a fresh invitation privately. PC B selects **Request connection**. Confirm the requester separately before allowing. The displayed device UUID is a claim, not proof of identity.

## Acceptance record

| Check | Expected observation | Actual result |
| --- | --- | --- |
| Decline, then try to reuse the same invitation | No image or input. A new invitation is required. | Pending |
| Leave a fresh invitation idle for over 3 minutes | Listener closes. Reuse fails. | Pending |
| Allow viewing only | B sees A's selected monitor. B cannot click or type on A. A sees the sharing indicator. | Pending |
| End on A with the stop button | Viewer exits. Host is idle. The previous invitation cannot reconnect. | Pending |
| Allow control via a fresh request | A sees Remote control on the indicator. Test typing a sample sentence into Notepad. | Pending |
| Exercise mouse and keyboard | Verify left/right click, double click, drag, wheel and Ctrl+A. No stuck modifiers after focus changes. | Pending |
| Resize B's viewer, press F11 twice | Viewport scales correctly. Blank margins do not generate clicks. | Pending |
| End on B while a key or button is held | A's input is released. No further action is accepted. | Pending |
| Repeat at 1080p, secondary display, mixed DPI | Verify four corners and center. Check a monitor to the left of the primary if available. | Pending |
| Lock A, switch displays or disconnect a display | Sharing ends. Unlocking requires a fresh invitation. | Pending |
| Disconnect the network mid-session | The session times out. No reboot, power action or unattended reconnection. | Pending |
| Host shortcut when displayed | Ctrl+Alt+Shift+Q ends sharing. If unavailable, use Stop sharing. | Pending |
| Session duration | A continuous session ends after 30 minutes. | Pending |

## Measurements

Use 60 seconds each of idle desktop, document scrolling, and rotating a non-sensitive CAD model. For each run record selected cap, actual frame dimensions, observed FPS range and RTT, CPU/GPU load on both PCs and LAN throughput. Do not infer the final H.264 performance target from this JPEG prototype. Stop testing if consent, stop controls or input isolation fail.

## Troubleshooting

- **No local address** — connect to a private IPv4 LAN in 10/8, 172.16/12 or 192.168/16. Refresh and pick the adapter reachable by the other PC. Check Wi-Fi client isolation and any VPN routing.
- **Cannot connect** — confirm A is waiting, the invitation is fresh and the private firewall profile allows this exact program. Each listener handles one attempt. A failed attempt or unrelated connection can consume the listener.
- **No picture** — try the primary monitor, check Windows screen capture permissions and GPU drivers. Secure desktops and protected content may be blank.
- **Keyboard behaves differently** — match keyboard layouts for the trial. Input uses Windows virtual keys. Windows keys, F11, F12 and local window shortcuts are reserved. Never type sensitive credentials through the prototype.
- **Stop** — use Stop sharing on the host or Disconnect on the viewer. If the interface is unresponsive, close the process locally. If a modifier appears held, press and release it locally.
- **Logs** — the current user's %LOCALAPPDATA%\RemoteDesk folder contains device-id, events.log and at most one rotated log. Include relevant timestamps and exception class names in a bug report. Remove identifying information and all invitations before sharing logs.
