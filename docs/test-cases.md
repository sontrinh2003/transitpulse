# Appendix: test cases

TransitPulse has **124 automated test cases**: 114 in the .NET suite (103 test methods, four of them data-driven with several rows) and 10 in the dashboard suite. Every one was written before the code it tests and seen to fail first.

```bash
dotnet test                    # .NET suite: needs local Postgres and Redis
cd web && npm test -- --run    # dashboard suite
```

Tests marked **★** pin the failure modes most likely to hurt a real user: bad live data, a service being down, trains after midnight, and having no data yet.

## Configuration (`SettingsTests`)

| Test | What it proves |
|---|---|
| `Load_Empty_UsesDefaults` | Every setting has the documented default, including the live feed URLs and `FEED_KEY_HEADER=KeyID`. |
| `Load_LiveWithoutKey_Throws` | Live mode without `TRANSIT_API_KEY` fails at startup with a clear message. |
| `Load_NonPositiveInterval_Throws` | A zero or negative number setting is rejected and named. |
| `Load_TwoInvalid_ReportsBoth` | Every invalid setting is reported at once, not one per restart. |
| `ToSafeString_NeverContainsKey` | The startup log line masks the API key as `***`. |
| `ToString_NeverContainsKey` | Printing the settings object never leaks the key. |

## Repository hygiene (`ScaffoldTests`)

| Test | What it proves |
|---|---|
| `Gitignore_ExcludesEnvFile` | `.env`, where secrets live, can't be committed. |

## Domain rules (`DomainTests`, `MelbourneTimeTests`)

| Test | What it proves |
|---|---|
| `IsOnTime_UsesFourMinutesFiftyNineSeconds` (3 rows) | 299 s late is on time, 300 s is not, early is on time: Victoria's punctuality standard. |
| `Percent_RoundsToOneDecimal` | On-time percentages round to one decimal (41/50 → 82.0, 2/3 → 66.7). |
| `Percent_NoArrivals_IsNull` | No arrivals means "no figure", not 0%. |
| `Classify_BusBeatsDelayBeatsNormal` (5 rows) | A section's state: bus replacement outranks delay; delay starts at the threshold; no data counts as normal. |
| `LineStatusOf_WorstSectionWins` | A line is as bad as its worst section. |
| `DistanceMetres_FlindersToSouthernCross` | Distance maths is right on a known pair of stations (about 1.3 km). |
| `StationDisplayName_StripsSuffix` (3 rows) | "Flinders Street Railway Station" displays as "Flinders Street". |
| `ParseGtfsTime_AcceptsHoursPast24` | Timetable times like `25:10:00` (after midnight) parse. |
| `Today_UsesMelbourneDate` | "Today" is Melbourne's date, not the server's (UTC). |
| `ToInstant_CountsFromNoonMinus12h_OnDstStartDay` | Timetable times stay correct on the day daylight saving starts. |
| `ToInstant_AfterMidnightBelongsToServiceDate` | A 1:10 am train belongs to the previous day's timetable. |

## Reading the live feeds (`FeedAnalyzerTests`)

| Test | What it proves |
|---|---|
| `StopDelays_UsesArrivalThenDepartureThenPrevious` | A stop's delay comes from its arrival, else departure, else the previous stop. |
| `StopDelays_FirstStopWithoutDelay_IsZero` | A trip's first stop with no delay data counts as 0. |
| `StopDelays_MapsPlatformToStation` | Platform-level stop IDs are mapped to their station. |
| `StopDelays_CarriesTripDetails` | Trip, route, start date and arrival time are kept. |
| `StopDelays_CancelledTripFlagged` | Cancelled trips are marked. |
| `StopDelays_CancelledTripWithoutStops_StillReported` | A cancellation with no stop list is still recorded. |
| `SectionDelays_AveragesAcrossTrips` | A section's delay is the average over the trips crossing it. |
| `SectionDelays_ReverseDirectionCountsSameSection` | Up and down trains count towards the same section. |
| `SectionDelays_NonAdjacentPairIgnored` | Express runs that skip stations don't invent section data. |
| `SectionDelays_CancelledTripExcluded` | Cancelled trips don't affect delays. |
| `Alerts_ExpiredExcluded` | Only alerts active now are shown. |
| `Alerts_ImpactPeriodUsedWhenNoActivePeriod` | Alerts using the newer `impact_period` field are timed correctly too. |
| `Alerts_ActiveUntilIsLatestEnd` | An alert's "until" time is right. |
| `Alerts_BusReplacementDetected` (4 rows) | "Buses replace trains" wording is detected; "bus stop moved" is not. |
| `Alerts_StopsMappedToStations` | Alert stops are mapped to stations. |
| `BusSections_SpanBetweenOuterStations` | A bus replacement covers every section between its outermost stations. |
| `BusSections_SingleStation_Empty` | An alert naming one station doesn't invent a bus section. |

## Database (`MigratorTests`, `ObservationRepositoryTests`, `StaticDataRepositoryTests`, `WorkerStatusRepositoryTests`)

| Test | What it proves |
|---|---|
| `Migrator_IsIdempotent` | Running migrations twice applies each once. |
| `Observations_DuplicateIgnored` | An arrival seen on several polls is recorded once. |
| `Observations_CountsOnTime` | On-time counts use the 299-second rule. |
| `Observations_RetentionDeletesOld` | History older than the retention period is deleted. |
| `Lines_ReturnStationsInOrder` | Lines come back with stations in line order and display names. |
| `PlatformToStation_MapsPlatformsAndStations` | The platform-to-station map covers trains only. |
| ★ `Departures_After24h_UsePreviousServiceDate` | At 1:05 am, a train timetabled `25:10:00` yesterday appears. |
| `Departures_RespectsCalendarAndExceptions` | Weekday-only services, plus added and removed dates, are honoured. |
| `Departures_FinalStopExcluded` | A train ending at a station isn't listed as departing it. |
| `RoutesNear_ReturnsWithinRadiusSortedByDistance` | Nearby tram and bus routes are within the radius, closest first. |
| `Status_RecordsSuccessAndError` | The Worker's last success and last error are stored. |

## Importer (`ImporterTests`, `ImporterProcessTests`)

| Test | What it proves |
|---|---|
| `Import_Mini_LoadsTwoLinesInOrder` | The sample timetable loads 2 lines and 19 stations in the right order. |
| `Import_PlatformStops_MapToParentStation` | Timetable rows are stored against stations, so departures are found. |
| `Import_TramAndBusRoutesNear` | Tram and bus routes near Malvern are found; a far-away route is not. |
| ★ `Import_NestedInnerZip_IsRead` | Transport Victoria's real layout (a zip per mode inside the zip) is read. |
| ★ `Import_MissingModeFolder_FailsWithMessage` | No metro train data fails loudly instead of importing nothing. |
| `Import_MissingTramFolder_WarnsAndContinues` | Missing tram or bus data is a warning, not a failure. |
| `Import_RunTwice_ReplacesData` | Re-running replaces data rather than duplicating it. |
| `Importer_Success_ExitsZero` | The real executable exits 0 on success, with no crash on shutdown. |
| `Importer_BadSource_ExitsOneWithMessage` | It exits 1 with a clear message on a bad source. |

## Dashboard snapshot and alternatives (`SnapshotBuilderTests`, `SnapshotStoreTests`, `AlternativesTests`)

| Test | What it proves |
|---|---|
| `Build_SectionsColouredByRules` | Every section gets its state and average delay; the line gets its status. |
| `Build_OtherLinesTripsDoNotColourThisLine` | Track shared by two lines is coloured by each line's own trains. |
| `Build_LineDisruptedWhenBusSection` | A bus replacement makes the line "disrupted". |
| `Build_AlertMatchedByStation` | A station-only alert (a lift outage) shows on every line through it. |
| `Build_AlertWithRoutes_AppliesOnlyToThoseRoutes` | A Sandringham alert doesn't appear on the Frankston line. |
| `Build_RecordsStopDelaysAndCancelledTrips` | Per-stop delays and cancellations are kept for departures. |
| `Postgres_RoundTrips` | The snapshot saves and loads intact from Postgres. |
| `Redis_RoundTrips` | The snapshot saves and loads intact from Redis. |
| `Alternatives_OrderAndWording` | Order and exact wording: replacement buses, other train lines, nearby routes, journey planner. |
| `Alternatives_OtherLineStatusShownWhenNotNormal` | "(currently delayed)" is added when the suggested line has problems. |
| `Alternatives_NoBusReplacement_NoBusLine` | Replacement buses are only mentioned when there are some. |
| `Alternatives_NeverIncludesTimes` | No tram or bus times are ever shown (there's no live data for them). |
| `Alternatives_ExcludesAffectedLine` | The disrupted line is never suggested as its own alternative. |
| `Alternatives_CapsNearbyAtEight` | At most eight nearby routes are listed. |

## Worker (`LiveFeedSourceTests`, `ReplayFeedSourceTests`, `PollingServiceTests`, `SingletonLockTests`, `BackoffTests`, `SampleGeneratorTests`, `WorkerHealthTests`)

| Test | What it proves |
|---|---|
| `Live_SendsKeyHeaderAndParses` | The key goes in the configured header to both feed URLs. |
| `Live_Non2xx_ReturnsError` | An HTTP 429 becomes a clear error, not a crash. |
| ★ `Live_MalformedBody_ReturnsError` | An HTML error page instead of feed data is caught. |
| `Live_Error_NeverContainsKey` | Error messages never contain the key. |
| `Replay_ShiftsTimesToNow` | Recorded feeds are shifted to the current time and date. |
| `Replay_CyclesThroughFiles` | Replay loops through its files. |
| `Replay_EmptyDirectory_ReturnsError` | Missing sample files give a message that says how to make them. |
| `Poll_Success_SavesSnapshotToBothStores` | A good poll writes Postgres and Redis and records success. |
| ★ `Poll_FeedReturns429_KeepsSnapshotAndRecordsError` | A failed fetch keeps the last good snapshot and records the error. |
| `Poll_RecordsArrivedStopsOnce` | Arrivals are recorded once for the on-time history. |
| `Poll_ReplayMode_MarksSnapshotAsSample` | Replayed data is marked as sample data. |
| `Poll_LiveMode_NotSample` | Live data is not. |
| ★ `Poll_RedisDown_StillWritesPostgres` | Redis being down doesn't stop polling. |
| `Lock_SecondWorkerStandsBy` | A second Worker waits instead of polling; it takes over when the first goes. |
| `Lock_DeadConnection_NoLongerCountsAsHeld` | After a Postgres restart, a Worker notices it lost the lock. |
| `Lock_ReacquireWhileHeld_StaysTrue` | Holding the lock is stable across polls. |
| `Backoff_DoublesToMaxAndResets` | Failures double the wait up to 5 minutes; success resets it. |
| `GenerateSamples_ProducesReadableFeeds` | Generated sample feeds parse and include the bus replacement. |
| `Health_LiveAndStatus` | The Worker's health port answers with its lock and poll status. |

## API (`ApiTests`)

| Test | What it proves |
|---|---|
| `Lines_ReturnsStatusAndOnTime` | Each line's status and on-time figures today and over 7 days. |
| `Line_ReturnsSectionsAndSettings` | Line detail includes stations, sections, the alternatives threshold, data time and the sample-data flag. |
| `Line_UnknownReturns404` | An unknown line is a 404. |
| `Line_StaleFlag` | Data older than `STALE_AFTER_SECONDS` is flagged as stale. |
| `Alternatives_BadStations400` | Stations not on the line are a 400. |
| `Alternatives_BusFirstThenNearby` | The endpoint returns alternatives, with real nearby trams from the database. |
| `Departures_MergesDelays` | Departures combine the timetable with live delays and cancellations. |
| `Departures_SortedByExpectedTime` | Departures are listed in the order trains will actually leave. |
| `Departures_UnknownStation404` | An unknown station is a 404. |
| ★ `Lines_RedisDown_FallsBackToPostgres` | With Redis down, the API still answers from Postgres. |
| ★ `Lines_NoSnapshot_Returns503` | Before any data exists: a 503 "no data yet", never a 500. |
| `Ready_AllUp_Ok` | Readiness is "ok" with the snapshot's age. |
| ★ `Ready_RedisDown_Degraded` | Redis down means "degraded" but still ready (200). |
| ★ `Ready_PostgresDown_503` | Postgres down means not ready (503). |
| `Live_AlwaysOk` | Liveness answers even when Postgres is down. |

## Dashboard (`web/src`)

| Test | What it proves |
|---|---|
| ★ `NetworkView_NoData_ShowsWaiting` | Before any data: "Waiting for data", not an error. |
| `NetworkView_ListsLinesWithStatusAndOnTime` | Each line shows its status in words and today's on-time figure. |
| `LineStrip_RendersStatesWithText` | Delays and bus replacements are written out, not shown by colour alone. |
| `LineStrip_GroupsConsecutiveDisruptedSectionsIntoOneStretch` | A disrupted stretch gets one label and one "Other ways to travel" button covering all of it. |
| `LineView_ShowsAlternativesOnlyWhenTriggered` | Alternatives are offered only for bus replacements and delays past the threshold. |
| `StaleBanner_ShowsWhenStale` | Old data is announced. |
| `LineView_SampleData_IsLabelled` | Sample data is labelled as such. |
| `LineView_LiveData_NoSampleLabel` | Live data isn't. |
| `LineView_ShowsDataTimeInMelbourne` | "Data as of" is shown in Melbourne time whatever the viewer's time zone. |
| `Footer_HasAttribution` | The CC BY 4.0 attribution is always shown. |
