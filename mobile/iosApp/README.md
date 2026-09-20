# iOS M1 auth lifecycle shell

iosApp contains the DEBUG-only SwiftUI device-code login shell. The shared KMP
framework is named FleetShared; a macOS/Xcode host should generate or attach
that framework from :shared and add it to the Xcode target.

The view uses MobileAuthCoordinator for device-code login, refresh, and the
Account Fleet query. OAuth session values remain in memory only, and the view
does not use Keychain, UserDefaults, files, or request/response logging. The
current Windows host has no macOS/Xcode runtime, so iOS runtime verification
pending.