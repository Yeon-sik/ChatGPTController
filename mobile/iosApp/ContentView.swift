import SwiftUI
import UIKit
import FleetShared

struct ContentView: View {
    #if DEBUG
    @State private var coordinator = MobileAuthCoordinator()
    @State private var verificationUrl = ""
    @State private var userCode = ""
    @State private var status = "Ready. Sign in with ChatGPT device code."
    #endif

    var body: some View {
        #if DEBUG
        Form {
            Section("Account Fleet M1 Auth Lifecycle") {
                Button("ChatGPT 계정 로그인") {
                    beginLogin()
                }
                if !verificationUrl.isEmpty {
                    Text("Verification URL")
                    Text(verificationUrl).font(.footnote).textSelection(.enabled)
                    Text("One-time code: \(userCode)").font(.headline)
                }
                Button("Account Fleet 조회") {
                    queryFleet()
                }
                Button("Refresh 후 Account Fleet 조회") {
                    refreshAndQuery()
                }
                Text(status)
            }
        }
        #else
        Text("M1 debug screen disabled")
        #endif
    }

    #if DEBUG
    private func beginLogin() {
        status = "Requesting device code..."
        coordinator.beginDeviceCodeLogin { result, error in
            DispatchQueue.main.async {
                guard let result, let authorization = result.authorization else {
                    status = "Login failed: \(result?.failure?.safeMessage ?? "unknown authentication error")"
                    return
                }
                verificationUrl = authorization.verificationUrl
                userCode = authorization.userCode
                if let url = URL(string: authorization.verificationUrl) {
                    UIApplication.shared.open(url)
                }
                status = "Browser opened. Approve the code; polling is running..."
                coordinator.completeDeviceCodeLogin(authorization: authorization) { completed, _ in
                    DispatchQueue.main.async {
                        guard let completed, completed.succeeded else {
                            status = "Login failed: \(completed?.failure?.safeMessage ?? "unknown authentication error")"
                            return
                        }
                        status = "Login succeeded. Querying Account Fleet..."
                        queryFleet()
                    }
                }
            }
        }
    }

    private func queryFleet() {
        status = "Querying Account Fleet..."
        coordinator.queryAccountFleet { result, _ in
            DispatchQueue.main.async {
                guard let result else {
                    status = "Query failed"
                    return
                }
                if result.succeeded {
                    status = "Query succeeded. Fleet snapshot received."
                } else if let authFailure = result.authFailure {
                    status = "Auth failed: \(authFailure.safeMessage)"
                } else {
                    status = "Query failed: \(result.usageFailure?.safeMessage ?? "unknown query error")"
                }
            }
        }
    }

    private func refreshAndQuery() {
        status = "Refreshing OAuth session..."
        coordinator.refreshSession { result, _ in
            DispatchQueue.main.async {
                guard let result, result.succeeded else {
                    status = "Refresh failed: \(result?.failure?.safeMessage ?? "unknown authentication error")"
                    return
                }
                queryFleet()
            }
        }
    }
    #endif
}