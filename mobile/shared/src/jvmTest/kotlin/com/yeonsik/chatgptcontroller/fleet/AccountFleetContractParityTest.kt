package com.yeonsik.chatgptcontroller.fleet

import java.io.File
import kotlinx.serialization.json.Json
import kotlinx.serialization.json.JsonElement
import kotlinx.serialization.json.JsonNull
import kotlinx.serialization.json.JsonObject
import kotlinx.serialization.json.jsonObject
import kotlinx.serialization.json.jsonPrimitive
import kotlin.test.Test
import kotlin.test.assertEquals
import kotlin.test.assertNotNull
import kotlin.test.assertNull

/**
 * KMP's independently implemented v1 fixture adapter. Do not share mapper
 * code with Desktop: the JSON contract is the parity boundary.
 */
class AccountFleetContractParityTest {
    @Test
    fun accountFleetV1FixturesMatchTheMobileMapper() {
        fixtureDirectory().listFiles { file -> file.extension == "json" }
            .orEmpty()
            .sortedBy { it.name }
            .forEach(::assertFixture)
    }

    private fun assertFixture(file: File) {
        val root = Json.parseToJsonElement(file.readText()).jsonObject
        val name = root.requiredString("name")
        assertEquals(1, root.requiredLong("schemaVersion"), "schema: $name")

        val previous = root["previous"]?.jsonObject?.let(::mapPrevious)
        val input = root.getValue("input").jsonObject
        val snapshot = QuotaWindowMapper.map(
            usage = usageFrom(input),
            resetCredits = resetCreditsFrom(input),
            previous = previous,
        )
        val expected = root.getValue("expected").jsonObject

        assertWindow(name, "fiveHour", snapshot.fiveHour, expected.getValue("fiveHour"))
        assertWindow(name, "weekly", snapshot.weekly, expected.getValue("weekly"))

        val expectedCredits = expected.getValue("resetCredits")
        val expectedCreditCount = expectedCredits.objectOrNull()
            ?.requiredLong("availableCount")
        assertEquals(expectedCreditCount, snapshot.resetCredits?.availableCount,
            "reset credits: $name")
    }

    private fun mapPrevious(previous: JsonObject): FleetQuotaSnapshot =
        QuotaWindowMapper.map(usageFrom(previous, defaultQuotaKey = "windows"), null)

    private fun usageFrom(
        source: JsonObject,
        defaultQuotaKey: String = "defaultQuota",
    ): DirectUsageResponseDto {
        val windowsOwner = if (defaultQuotaKey == "defaultQuota") {
            source.getValue(defaultQuotaKey).jsonObject
        } else {
            source
        }
        val windows = windowsOwner.jsonArrayOrEmpty("windows")
        val defaultRateLimit = DirectRateLimitDto(
            primaryWindow = windows.getOrNull(0)?.jsonObject?.toWindow(),
            secondaryWindow = windows.getOrNull(1)?.jsonObject?.toWindow(),
        )
        val additional = source.jsonArrayOrEmpty("additionalQuota")
            ?.mapIndexed { index, item ->
                AdditionalRateLimitDto(
                    meteredFeature = "fixture-$index",
                    rateLimit = DirectRateLimitDto(
                        primaryWindow = item.jsonObject.toWindow(),
                    ),
                )
            }
        return DirectUsageResponseDto(
            rateLimit = defaultRateLimit,
            additionalRateLimits = additional,
            rateLimitResetCredits = resetCreditsFrom(source),
        )
    }

    private fun resetCreditsFrom(source: JsonObject): ResetCreditSummaryDto? =
        source["resetCredits"]?.objectOrNull()?.let { credits ->
            ResetCreditSummaryDto(availableCount = credits.requiredLong("availableCount"))
        }

    private fun JsonObject.toWindow(): DirectRateLimitWindowDto =
        DirectRateLimitWindowDto(
            usedPercent = doubleOrNull("usedPercent"),
            remainingPercent = doubleOrNull("remainingPercent"),
            windowDurationMins = longOrNull("windowDurationMins"),
            resetAtUnixSeconds = longOrNull("resetsAtUnixSeconds"),
        )

    private fun assertWindow(
        fixtureName: String,
        windowName: String,
        actual: FleetQuotaWindow?,
        expected: JsonElement,
    ) {
        val expectedObject = expected.objectOrNull()
        if (expectedObject == null) {
            assertNull(actual, "$windowName absent: $fixtureName")
            return
        }

        val window = assertNotNull(actual, "$windowName present: $fixtureName")
        assertEquals(
            if (windowName == "fiveHour") 300L else 10080L,
            window.windowDurationMins,
            "duration: $fixtureName/$windowName",
        )
        assertEquals(expectedObject.doubleOrNull("usedPercent"), window.usedPercent,
            "used: $fixtureName/$windowName")
        assertEquals(expectedObject.doubleOrNull("remainingPercent"), window.remainingPercent,
            "remaining: $fixtureName/$windowName")
        assertEquals(expectedObject.longOrNull("resetsAtUnixSeconds"), window.resetsAtUnixSeconds,
            "reset: $fixtureName/$windowName")
        assertEquals(
            expectedObject.longOrNull("observedResetsAtUnixSeconds"),
            window.observedResetsAtUnixSeconds,
            "observed reset: $fixtureName/$windowName",
        )
        assertEquals(
            QuotaResetTimingState.valueOf(expectedObject.requiredString("timingState")),
            window.resetTimingState,
            "timing state: $fixtureName/$windowName",
        )
    }

    private fun fixtureDirectory(): File {
        var directory: File? = File(System.getProperty("user.dir"))
        while (directory != null) {
            val candidate = File(directory, "contracts/account-fleet/v1/fixtures")
            if (candidate.isDirectory) return candidate
            directory = directory.parentFile
        }
        error("Account Fleet v1 fixtures were not found")
    }

    private fun JsonElement.objectOrNull(): JsonObject? =
        if (this is JsonObject) this else null

    private fun JsonObject.requiredString(name: String): String =
        getValue(name).jsonPrimitive.content

    private fun JsonObject.requiredLong(name: String): Long =
        getValue(name).jsonPrimitive.content.toLong()

    private fun JsonObject.longOrNull(name: String): Long? =
        this[name]?.takeUnless { it is JsonNull }?.jsonPrimitive?.content?.toLong()

    private fun JsonObject.doubleOrNull(name: String): Double? =
        this[name]?.takeUnless { it is JsonNull }?.jsonPrimitive?.content?.toDouble()

    private fun JsonObject.jsonArrayOrEmpty(name: String): List<JsonElement> =
        (this[name] as? kotlinx.serialization.json.JsonArray).orEmpty()
}
