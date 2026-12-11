# LanMediaController v3.0 — LocalSend-Style Pure-LAN Protocol

All 4 native clients (`Windows`, `macOS`, `Android`, `iOS`) implement this **100% pure-LAN, zero-room, zero-cloud** protocol modeled directly on **LocalSend**:

## Discovery & Transport (Port `53318`)

1. **UDP Multicast & Subnet Broadcast (`224.0.0.167:53318` + subnet broadcast)**:
   - Sends `DeviceAnnouncement` JSON with `announce: true` on startup and when clicking **扫描附近设备**.
   - Any peer receiving `announce: true` immediately registers back via direct TCP HTTP `POST /api/lmc/v1/register`.
2. **Active Parallel `/24` HTTP Subnet Sweep (`POST http://<subnet>.1..254:53318/api/lmc/v1/register`)**:
   - Sweeps the local `/24` LAN concurrently (~1.2 seconds total), defeating home routers that drop Wi-Fi UDP multicast/broadcast packets.
   - Bidirectional single-roundtrip exchange: the HTTP `200 OK` response body returns the receiver's own `DeviceAnnouncement` + live `PlayerState`!
3. **One-Way Firewall Command Piggybacking**:
   - Control commands go directly via `POST http://<peer.ip>:<peer.port>/api/lmc/v1/command`.
   - If a peer's inbound firewall blocks the direct POST, the command is queued in `pendingCommands` and delivered in the HTTP `200 OK` response the next time that peer syncs (within 1.5s).
4. **Manual IP Quick-Connect**:
   - Optional `+ 手动 IP` connects directly to any LAN IP across complex subnets/VLANs.

## Native Auto-Start on Boot / Login

- **Windows**: `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` (`"<exe>" --minimized`), launches silently to system tray.
- **macOS**: LaunchAgent `~/Library/LaunchAgents/com.liangyu.lanmediacontroller.mac.plist` (`--minimized`), launches silently to menu bar.
- **Android**: `BootReceiver` listening to `BOOT_COMPLETED` / `MY_PACKAGE_REPLACED` when the in-app auto-start toggle is enabled, launching `LanSyncService` foreground service.
- **iOS**: Background keep-alive (`UIBackgroundModes: audio` silent mix-with-others loop) while open; Apple OS does not permit third-party boot auto-launch.
