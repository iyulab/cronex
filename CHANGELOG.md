# Changelog

All notable changes to Cronex are documented here.

Versions are `0.x` and breaking changes may occur in a minor bump. Dependency floors are treated as
part of the public surface: raising one can break a consumer's restore, so a raise is called out
here even when no code changed.

## 0.10.0 — 2026-12-29

### Fixed
- **Breaking: a day field that begins with `*` and has a step counts as `*`, as in Vixie cron.** `0 0 */2 * MON` fires on the Mondays that
  fall on an odd day; it fired on every odd day and on every Monday. The same holds for a step in the day of week (`0 0 1 * */2`).
  Expressions with a plain `*`, or without a `*` in either day field, are unchanged. Migration: to keep the old days, write the step
  without a leading `*` (`0 0 1-31/2 * MON`).
- **`Describe()` says "or" where either day field is enough**: `0 0 13 * FRI` is "At midnight on day 13 or on Friday". It read as Friday the 13th.
- **`Describe()` names the fields where it said only "On schedule", or nothing**: `0 */2 * * *` is "Minute 0 past every 2 hours", `5-1 * * * *` is
  "Minutes 5 through 1". A time list longer than 12 entries is described by its fields too.
- **An occurrence up to 40 years away is found** (before: 4). February 29 on a given weekday, or after a century year, came back as "no next occurrence".

## 0.9.0 — 2026-12-24

### Changed
- **Breaking: an interval expression fires through both passes of the repeated hour when the clock moves back**, as the specification says. `0 * * * *` in `America/New_York` now fires at 01:00 EDT and again at 01:00 EST; the second pass used to be skipped. An expression that names fixed times (`30 1 * * *`) still fires once. To run once per calendar hour, list the hours (`0 0,1,2 * * *`) instead of a wildcard, range or step.

### Fixed
- **The next occurrence is always later than the time asked about**: in a time zone with DST, `GetNextOccurrence` could return the same or an earlier time - before a spring-forward gap (`0 * * * *` asked at 01:00) and inside the second pass of a fall-back hour. `Enumerate` then repeated the same occurrence, a trigger fired again and again, and `catchup:skip`, `catchup:once` or a disabled trigger never finished walking its backlog.

## 0.8.1 — 2026-12-10

### Dependencies
- Re-pinned third-party packages: `Microsoft.Extensions.Hosting.Abstractions` 11.0.0 -> 11.0.1.

## 0.8.0 — 2026-12-07

### Changed
- **Breaking: `Cronex.Net.Hosting` now requires `Microsoft.Extensions.Hosting.Abstractions` 11.0.0 or higher** (was 10.0.14). A host that pins the 10.x `Microsoft.Extensions.*` packages directly must move them to 11 together with this package (restore reports NU1605 otherwise). The packages still target `net10.0`.

### Fixed
- **A relative `@once +Nm` follows the scheduler's `TimeProvider`**: `Register`, `Update` and `Register(TriggerDefinition, ...)` (so `AddCronex` triggers too) resolved the offset against the wall clock unless a `referenceTime` was passed, so a scheduler driven by a fake clock never fired it. An explicit `referenceTime` still wins; a scheduler on `TimeProvider.System` behaves as before.

### Documentation
- README: the validation example shows the real message (`Hour: value 25 out of range [0, 23]`), and the quick reference notes the optional leading seconds field.

### Dependencies
- `Microsoft.Extensions.Hosting.Abstractions` 10.0.0 -> 10.0.13 (`Cronex.Net.Hosting`).
- Re-pinned third-party packages: 2 .NET servicing pins (Microsoft.Extensions) 10.0.13 -> 10.0.14 (the 10.0.14 security servicing release).

## 0.7.1 — 2026-10-16

### Changed
- **`Cronex.Net.Hosting` depends on exactly the same `Cronex.Net` version** (`[x.y.z]`), not a floor. A consumer that pins a
  newer `Cronex.Net` while an older `Cronex.Net.Hosting` is resolved now gets restore warning NU1608 naming the pair
  (an error where warnings are errors) — before, the mismatched pair restored silently and could fail at run time.
- **The nuget.org «Release Notes» of every package link to the GitHub release of its version**, whose notes are this CHANGELOG's section for that version.

## 0.7.0 — 2026-10-05

### Changed
- **`CronexScheduler.StopAsync` takes a `CancellationToken`** (`StopAsync(CancellationToken cancellationToken = default)`).
  It bounds the wait for handlers already dispatched, as a host's shutdown timeout does: when the token is cancelled
  first, `StopAsync` throws `OperationCanceledException` and a handler that ignores its own token keeps running.
  Without a token the behaviour is unchanged. **Breaking** for binaries compiled against 0.6.x (the method signature
  changed); source that calls `StopAsync()` compiles unchanged.
- **The packages now carry the LICENSE text**, so an application that redistributes them can ship the MIT notice
  from the package itself.

## 0.6.2

### Changed
- **Documentation comments describe behaviour only.** Comments no longer refer to internal tracking or planning records.

## 0.6.1

### Fixed
- **A service provider disposed with `Dispose()` no longer throws when `Cronex.Net.Hosting` is registered.** `CronexScheduler` (a singleton) implemented only `IAsyncDisposable`, and a container or scope disposed with `Dispose()` throws on such a service ("type only implements IAsyncDisposable"); it now implements `IDisposable` too.

## 0.6.0

### Changed — `TickAsync` dispatches handlers without waiting for them (breaking)

`TickAsync` used to `await` each due trigger's handler in turn — a handler that took ten minutes
held up every other trigger's on-time firing for that same tick, and the automatic loop's next
poll besides. Nothing declared this serial-and-blocking behavior as an intended concurrency
policy; it fell out of the loop's original shape. `TickAsync` now dispatches each due handler
without awaiting it: a trigger's `FireCount`/`LastFired` still update synchronously as part of the
tick, but `TriggerCompleted`/`TriggerFailed` and the trigger's next `NextFireTime` only settle once
its dispatched handler finishes. A given trigger still cannot fire concurrently with itself —
claiming an occurrence clears `NextFireTime`, and only that dispatch's completion advances it.

Added `WaitForIdleAsync()` to observe that settling point deterministically — call it after
`TickAsync` when you need post-handler state (most existing test code assumed the old blocking
behavior implicitly and needs this call added). `StopAsync` now calls it internally before
returning, so a graceful shutdown still gives in-flight handlers the chance to finish.

Cancellation observed inside a handler (via the token passed to `TickAsync`) used to propagate out
of `TickAsync` itself; under non-blocking dispatch there is no longer a caller waiting on that
specific handler to rethrow to. The trigger's `NextFireTime` is still restored so the occurrence
isn't lost — the loop's own shutdown is unaffected, since `TickLoopAsync` observes the same
cancellation token independently on its own delay.

## 0.5.0

### Changed — `@every` first occurrence now measured from `Start()`, not `Register()` (behavior)

`docs/specification.md` §3.6 has always documented an `@every` trigger's first occurrence as
"scheduler start time + duration", but `Register()` computed it from the registration call itself.
In the common pattern of registering every trigger up front and calling `Start()` once at the end,
a large gap between the two caused `@every` triggers to fire much earlier than expected — sometimes
immediately. `Start()` now recomputes `NextFireTime` for every already-registered interval-kind
trigger from its own call time, matching the spec. A trigger `Register`ed after the loop is already
running is unaffected — there is no scheduler start left to re-anchor to, so it keeps firing
`duration` after its own registration, as before.

### Added — Multi-Instance Deployment guide

`README.md` documents two patterns for running Cronex across replicas without duplicate firing:
gating `Start()` behind a distributed lock, or coordinating leadership inside the handler via
trigger metadata. Cronex itself still has no distributed lock or leader election — this is
guidance, not new API surface.

## 0.4.1

### Fixed

- **`Cronex.Net.Hosting`**: `CronexBackgroundService` registered triggers and started the scheduler
  inside `ExecuteAsync`, which `BackgroundService.StartAsync` does not guarantee has progressed by
  the time it returns — `StartAsync` returns `Task.CompletedTask` the instant `ExecuteAsync` hasn't
  finished, which for a run-until-stopped service is immediately. A caller awaiting
  `IHostedService.StartAsync` could observe zero registered triggers and a scheduler that had not
  started yet (reproduced: 0 triggers read immediately after `await StartAsync()`, 1 after an
  arbitrary extra delay). Registration and `scheduler.Start()` now run inside an overridden
  `StartAsync`, synchronously before delegating to the base implementation — a caller that awaits
  `StartAsync` is guaranteed the scheduler is registered and running when it returns. First
  end-to-end consumer of `Cronex.Net.Hosting` inside this ecosystem (`ironhive-host`) hit this
  immediately; `Cronex.Tests` previously only asserted DI wiring, never that the hosted service
  actually ran — closed by `StartAsync_RegistersTriggersAndStartsScheduler_BeforeReturning`.

## 0.4.0

### Fixed

- **Breaking**: `stagger` offsets are now computed with a stable FNV-1a hash over the trigger ID's
  UTF-8 bytes instead of `string.GetHashCode()`. Even via the `StringComparison` overload,
  `GetHashCode()` uses .NET's randomized string hashing (Marvin32 with a per-process random seed) —
  the overload only changes comparison rules, not the seed. `stagger` is documented as "deterministic
  fixed offset ... based on trigger ID", but the old implementation gave every trigger ID a different
  offset on every process restart, and a different offset on every node in a multi-instance
  deployment — the exact stampede-avoidance scenario `stagger` exists for. The computed offset value
  for a given trigger ID changes as a result; anything asserting a specific stagger offset (there is
  no supported way to do this today — offsets are internal) would need to be updated. Golden values
  for representative IDs are locked by `StaggerHashTests`.
- `jitter` was redrawn on every poll of the same still-pending occurrence instead of once — the
  effective delay was `U[0, jitter)` retried every ~1s until a draw happened to be below the elapsed
  time, which skews the actual distribution well below the documented `U[0, jitter)` median. Jitter
  is now drawn once, when `NextFireTime` is set (registration, or recomputed after firing/skip), and
  held for that occurrence.
- The tick loop polled on a fixed 1-second `Task.Delay`, so sub-second `window`/`jitter` options were
  effectively unusable (a due-and-expired window could go unnoticed for up to a second) and a slow
  handler added directly to the next poll's delay with no correction. The loop now waits exactly
  until the nearest upcoming trigger's effective fire time (nominal occurrence + stagger + jitter),
  clamped to `[10ms, 1s]`.

### Added

- `ExpressionValidator.Validate` gained an optional `referenceTime` parameter (defaults to
  `DateTimeOffset.UtcNow`, same convention as `OnceSchedule.TryParse`) and two new error codes:
  - `E018` — an `@once` absolute datetime that has already passed. Previously this parsed
    successfully, registered successfully, and then silently never fired (`GetNextOccurrence`
    returns `null` for a past one-shot time) — the worst kind of failure, one that looks like
    success.
  - `E019` — a cron day-of-month/month combination that can never occur on any calendar (e.g.
    `30 2` — February 30th). Previously this also parsed successfully and silently never fired.
    Deliberately does not flag `29 2` (February 29th) — it's valid in leap years.
- Also fixed: `docs/specification.md`'s validation-rules table documented `E021` ("`max` must be
  positive") as if it were reachable. It never was — `max <= 0` is already rejected one layer
  earlier, during option parsing, as `E016`. Corrected the table; `E021` is reserved and unused.
- New `catchup` option (`{catchup:all|skip|once}`, default `all`) makes misfire behavior explicit
  instead of implicit. Previously, occurrences missed while the loop wasn't ticking (or a prior
  handler was still running) always fired one per subsequent tick with no way to opt out — the only
  behavior available is now the explicit `all` default. `skip` discards the whole missed backlog and
  resumes at the next occurrence after now; `once` fires only the most recent missed occurrence.
  Invalid `catchup` values are rejected by `ExpressionValidator` as `E016`.
- `?` is now accepted in the day-of-month and day-of-week cron fields as a synonym for `*` (Quartz's
  "don't care" token, used to sidestep the DOM/DOW OR-semantics ambiguity — e.g. `0 0 12 ? * MON`).
  Cronex already borrowed `L`/`W`/`LW`/`L-N`/`NW`/`#`/`DOWL` from Quartz; `?` was the one common
  Quartz token that previously failed to parse, blocking a straight paste of many real-world Quartz
  expressions.
- CI now runs on a `windows-latest` matrix leg alongside `ubuntu-latest` — this library's highest-
  risk area (timezone/DST handling, spec §3.5) had never actually run on Windows before. CI also
  gates on `dotnet format --verify-no-changes` and a `dotnet pack` build-validation (no artifact
  upload — CI validates, it doesn't publish). Neither check ran before, which is exactly how the
  README/`PackageId` mismatch fixed earlier in this release reached `main` unnoticed. Fixed the one
  real formatting violation the new gate found: 69 indentation errors in `CronexExpression.cs`'s two
  `switch` statements (block-braced `case` content wasn't indented one level deeper, contrary to
  `.editorconfig`) — whitespace-only, confirmed with `git diff --ignore-all-space` before committing.
- `Cronex.Net` now declares `<IsAotCompatible>true</IsAotCompatible>` and ships
  `TriggerDefinitionJsonContext`, a source-generated `JsonSerializerContext` for
  `TriggerDefinition`. Previously "JSON-serializable" only worked through reflection-based
  `System.Text.Json`, which Native AOT/trimming doesn't support — nothing verified this actually
  worked under AOT. Verified with a real `dotnet publish -r win-x64 -p:PublishAot=true` smoke app
  referencing this package: publishes with zero trim/AOT warnings, and the resulting
  fully-native, no-runtime-required executable correctly serializes/deserializes a
  `TriggerDefinition` through the new context and parses/evaluates a `CronexExpression`.
- `CronexScheduler.Update(id, expression, [handler], [referenceTime])` — 4 overloads (string or
  pre-parsed `CronexExpression`, keeping or replacing the handler) replace a trigger's expression in
  place. Previously the only way to change a running trigger's schedule was `Unregister` + `Register`,
  which creates a brand-new `TriggerRegistration` and resets `FireCount`/`LastFired` — a `{max:N}`
  trigger's count silently broke across every config reload. `Update` keeps the same registration,
  preserving both. `TriggerRegistration.Expression`/`Handler` are now mutable (lock-protected, like
  the fields that were already mutable after construction) to support this — no observable change
  for existing read-only usage.

## 0.3.3

### Fixed

- The tick loop no longer stops permanently when an event subscriber (`TriggerFiring`,
  `TriggerCompleted`, `TriggerFailed`, `TriggerSkipped`) throws. Previously an uncaught subscriber
  exception faulted the internal loop task; nothing observed the fault, `Start()` silently became a
  no-op afterward (the running-guard was still set), and every trigger stopped firing with no
  indication why. Each event invocation is now isolated, and a new `SchedulerFaulted` event reports
  any error the loop itself catches while continuing to run.
- A `TriggerCompleted` subscriber that threw was misattributed as a handler failure — the same
  `catch (Exception)` block around the handler call also covered the `TriggerCompleted` invocation,
  so a successful run could still fire `TriggerFailed`. `TriggerCompleted`/`TriggerFailed` now
  reflect only the handler's own outcome.
- Two concurrent `TickAsync` calls (e.g. a manual call racing the automatic loop) observing the same
  due trigger could both fire it once each, since the "is it due" read and the "claim it" write to
  `NextFireTime` were separate locked operations with a gap between them. Claiming an occurrence is
  now a single atomic compare-and-clear (`TriggerRegistration.TryClaim`).
- A disabled trigger left past its scheduled time re-reported `TriggerSkipped("disabled")` on every
  tick indefinitely, because `NextFireTime` was never advanced while disabled. It now advances past
  every occurrence already missed in a single tick, so a long-disabled trigger reports the skip once
  per backlog instead of once per poll.

### Added

- `CronexScheduler.SchedulerFaulted` — fired when the internal tick loop catches an unexpected error;
  the loop keeps running afterward.
- `CronexScheduler.IsRunning` — whether the automatic tick loop (via `Start()`) is currently active.

- `Cronex.Net.Hosting` declared `Microsoft.Extensions.Hosting.Abstractions` with the floating range
  `10.*`, so the floor written into the published nuspec was whatever version happened to be latest
  when the package was packed. The floor therefore moved between releases with no corresponding
  change in the source tree, and a consumer pinned below the new floor hit `NU1109` on restore with
  nothing in the diff or the release notes to explain it.

  The reference is now an exact lowest supported version, `10.0.0`. This **lowers** the floor
  relative to 0.3.2 (see below), so any consumer that could restore 0.3.2 can also restore 0.3.3.

  The test project references `Microsoft.Extensions.Hosting` at the same `10.0.0`, so the declared
  floor is exercised by the test run rather than only asserted in package metadata. A future need
  for a newer API now fails the build instead of silently moving the floor for consumers.

- Pinned the remaining floating ranges in the test and benchmark projects to the versions they were
  already resolving to. `Deterministic` builds were being restored against ranges that change
  underfoot.

### Added

- This changelog. Its absence is why the 0.3.2 floor move had nowhere to be recorded.

## 0.3.2

### Added

- The README is packed inside both packages, so the gallery page is no longer blank.

### Changed

- **Unintended, recorded retroactively:** the `Microsoft.Extensions.Hosting.Abstractions` floor of
  `Cronex.Net.Hosting` moved from `10.0.8` to `10.0.10`. This was a side effect of the floating
  `10.*` reference resolving at pack time, not a deliberate raise, and it was announced as having no
  behavioural change. Consumers pinned below `10.0.10` cannot restore 0.3.2 and should use 0.3.3,
  whose floor is `10.0.0`.

## 0.3.1

- Packages published under the `Cronex.Net` / `Cronex.Net.Hosting` ids.
