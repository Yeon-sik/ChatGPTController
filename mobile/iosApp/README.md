# iOS Account Fleet production shell

iosApp contains the SwiftUI Account Fleet dashboard and device-code login shell.
The shared KMP framework is named `FleetShared`; a macOS/Xcode host should
generate or attach that framework from `:shared` and add it to the Xcode target.

The view offers **Log in on this device** and **Share link** at device-code login. Share link passes only the public verification URL to the system share sheet; the one-time code remains on the originating app and must be typed manually in the browser. It never passes a user code, device-auth ID, profile ID, token, or account ID to the share sheet. Cancelling a new login removes its transient profile without persisting device-code state.

The view uses `MobileFleetCoordinator` for restore, device-code login, refresh,
rotation, multi-account isolation, and the Account Fleet query. Shared iOS
storage is implemented with Keychain; raw OAuth values are never shown in the
UI or written to logs, files, UserDefaults, or test fixtures. The current
Windows host has no macOS/Xcode runtime, so iOS runtime verification is
pending.