package com.yeonsik.chatgptcontroller.fleet

import kotlinx.serialization.json.Json

/** Side-effect-free decoder for the two direct HTTP response bodies. */
public object DirectResponseParser {
    private val json = Json {
        ignoreUnknownKeys = true
        explicitNulls = false
        isLenient = false
    }

    public fun parseUsage(body: String): DirectUsageResponseDto =
        json.decodeFromString<DirectUsageResponseDto>(body)

    public fun parseResetCredits(body: String): ResetCreditSummaryDto =
        json.decodeFromString<ResetCreditSummaryDto>(body)
}
