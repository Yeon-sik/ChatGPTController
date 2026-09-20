# iOS M0 shell

iosApp contains the DEBUG-only SwiftUI input shell. The shared KMP framework
is named FleetShared; a macOS/Xcode host should generate or attach that
framework from :shared and add it to the Xcode target.

The view keeps both fields in SwiftUI memory only, clears them on disappearance,
does not use Keychain/UserDefaults/files, and does not print request or response
data. M0 does not include auth refresh, credential import, persistence, or
background refresh.
