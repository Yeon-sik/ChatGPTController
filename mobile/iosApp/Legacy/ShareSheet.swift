import SwiftUI
import UIKit
import FleetShared

/**
 * This type accepts only the KMP URL-only payload. It cannot receive a device
 * code, device-auth identifier, profile ID, access token, or refresh token.
 */
struct DeviceCodeLinkShareSheet: UIViewControllerRepresentable {
    let linkShare: DeviceCodeLinkShare

    func makeUIViewController(context: Context) -> UIActivityViewController {
        UIActivityViewController(
            activityItems: [linkShare.text],
            applicationActivities: nil
        )
    }

    func updateUIViewController(_ uiViewController: UIActivityViewController, context: Context) {}
}