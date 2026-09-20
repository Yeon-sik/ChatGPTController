import SwiftUI
import FleetShared

struct ContentView: View {
    #if DEBUG
    @State private var accessToken = ""
    @State private var accountId = ""
    @State private var status = "Ready. Credentials are not stored."
    #endif

    var body: some View {
        #if DEBUG
        Form {
            Section("Account Fleet M0 Direct Query") {
                SecureField("Access token (memory only)", text: $accessToken)
                TextField("ChatGPT account id (memory only)", text: $accountId)
                Button("Query Account Fleet") {
                    query()
                }
                Text(status)
            }
        }
        .onDisappear {
            accessToken = ""
            accountId = ""
        }
        #else
        Text("M0 debug screen disabled")
        #endif
    }

    #if DEBUG
    private func query() {
        guard !accessToken.isEmpty, !accountId.isEmpty else {
            status = "Both runtime fields are required."
            return
        }

        status = "Querying..."
        let credential = EphemeralFleetCredential(
            accessToken: accessToken,
            accountId: accountId
        )
        let client = DirectUsageClient()
        client.query(credential: credential, previous: nil) { result, error in
            DispatchQueue.main.async {
                if error != nil {
                    status = "Query failed"
                } else if result != nil {
                    status = "Query completed. Shared snapshot received."
                } else {
                    status = "Query returned no result"
                }
            }
        }
    }
    #endif
}
