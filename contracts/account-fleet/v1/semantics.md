# Account Fleet Contract v1

This directory is the language-neutral source of truth for Account Fleet
meaning. Desktop C# and mobile KMP deliberately keep independent adapters and
implementations; both must consume every JSON fixture in `fixtures/`.

## Core quota values

- The only core Fleet quota source is the canonical/default quota bucket. On
  App Server payloads this is the `codex` bucket; on the direct mobile payload
  it is the top-level default `rate_limit`. Additional/model-specific buckets
  must not replace these values.
- `FiveHour` is exactly `300` minutes. `Weekly` is exactly `10080` minutes.
  Window field position is not an identity rule.
- `usedPercent` is server supplied when present. `remainingPercent` is server
  supplied when present, otherwise it is `clamp(100 - usedPercent, 0, 100)`.
  If neither is available, the value is unknown.
- `resetsAtUnixSeconds` is a countdown target only when its timing state is
  `Exact`. `observedResetsAtUnixSeconds` retains the raw observed server value
  for the next comparison, even when no countdown may be shown.
- A missing reset timestamp has timing state `Unknown`.
- If an unused window (`usedPercent == 0`) follows another unused observation
  and its reset changes by **more than 30 seconds**, it is
  `NotStartedUnknown`: expose the observed timestamp but do not expose a
  countdown target. Once classified this way it remains so while the window is
  still unused.
- Reset-credit availability is a Fleet value. The count is authoritative when
  present; any item details are optional and must never expose opaque IDs.

## Account data state

- `stale` means a previous successful Fleet snapshot is retained after a newer
  refresh/query cannot validate current data. It never means live usage.
- `authentication-required` means the account cannot establish an authorized
  session and requires sign-in again. A transport failure remains offline, not
  authentication-required.

## Fixture schema

Each JSON file has `schemaVersion: 1`, an `input` object, and an `expected`
object. `input.defaultQuota.windows` models the sole canonical/default bucket;
`input.additionalQuota` is deliberately auxiliary. `previous.windows` is the
previous canonical observation. Timestamps are Unix seconds. Omitted values
are semantically unknown.

The fixture assertions cover the stable product fields only. Platform display
strings, local timezone conversion, token storage, and transport details are
outside this contract.
