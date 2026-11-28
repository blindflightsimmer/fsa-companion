# FSA Companion — how it works and the rules it keeps

This is the developer's map of FSA Companion. The user guide is the [README](../README.md).

FS Airlines support lives only here. It is not, and will not be, part of MSFS Blind Assist (BA), where it was first written before moving out. The FS Airlines code under `src/FsaCompanion/Services/` and `src/FsaCompanion/Forms/FsAirlinesForm*.cs` is BA's, with its namespaces changed; everything BA provided around it is replaced by a small piece of this project's own.

## Layout

| Folder | What is in it |
|---|---|
| `Services/` | SimBrief (`SimBriefPlans`), plan matching (`FsaPlanMatch`), the airline leaderboard (`FsaLeaderboard`), adding routes (`FsaRouteInsert`), and the FS Airlines code: the client reader (`FsaClientWindow`, `FsaOcr`, `FsaPageBuilder`), the log watcher (`FsaLogWatcher`, `FsaLogParser`), the penalty guard (`FsaPenaltyGuard`), the API and website (`FsaApiClient`, `FsaWebsite`, `FsaPackages`), the ready check, the runway picker, and `FsAirlinesService`, which ties them together |
| `Forms/` | The main window (`FsAirlinesForm`): the Flight tab that follows the flight (`FsAirlinesForm.Flight.cs`: stages, SimBrief plan, ready list, last flight and the trip back), the Airline tab (`FsAirlinesForm.Airline.cs`), Packages and the divert helper (`.Extras.cs`), the menu, updates and the runway suggestion (`.App.cs`); `FsaAddRouteDialog`; Settings (`SettingsForm` + `FsAirlinesPanel`) |
| `Sim/` | `SimConnectManager`: its own SimConnect link. It sends the guard's 1 Hz frame and the aircraft's ICAO type (ATC MODEL), and connects and reconnects by itself |
| `NavData/` | `NavDatabase`: read-only access to a Little Navmap-schema database (the one BA builds with navdatareader). Optional |
| `Accessibility/` | Speech, copied from BA: NVDA's controller client, Tolk for other screen readers, Windows speech as the fallback, and a 900 ms queue |
| `Infrastructure/` | Settings (`%APPDATA%\FSACompanion\settings.json`), the log (`logs\companion.log`), paths, the update check and the self-updater (`UpdateChecker`, `AutoUpdater`) |
| `Controls/` | BA's accessible tab control and in-place list box |

`Program` picks `SimConnect.dll` (FS2024's when that sim is running, else FS2020's, which also talks to FS2024) before anything touches a SimConnect type, then `CompanionApp` builds the pieces. `GlobalHotkeys` registers Ctrl+Alt+Shift+A and Ctrl+Alt+Shift+S.

## What differs from the version first written inside BA

- Support is always on. BA's "Enable FS Airlines support" box is gone, because opening the app is the opt-in.
- BA set its destination runway when a flight started, and had a "Use as BA destination" button. Here, **Suggest landing runway** speaks the same pick (`FsaRunwayPicker`) instead.
- Airport names, runways, nearby airports and the guard's departure and arrival positions come from `NavDatabase` when one is found. Without one they degrade: ICAO codes instead of names, no runway suggestion, no nearby list, no low-altitude rule.
- Escape minimizes the window and the app keeps running. Alt+F4 and **File, Exit** quit.
- The only thing taken from BA at run time is its navigation database (`NavDatabase.Find`), read-only. On first run, with no sign-in saved, Settings opens.

## Rules (keep them)

1. **Never patch, inject into or replay the FSAirlines client, and never send its uploads ourselves.** The client runs an anti-cheat checker (`CCheatDetector`: fuel, position, surface), and FS Airlines takes the revenue away from confirmed cheat flights. The app only reads the client's window (window messages, and a `PrintWindow` capture read with Windows OCR) and its debug log. It works the client's own controls with the same messages a mouse click would send. Labels are fixed through Windows' Dynamic Annotation (`IAccPropServices`), which leaves the program untouched.
2. **Every message to the client is posted, or sent with a timeout.** Presses are posted. Reads use `SendMessageTimeout` with a 250 ms limit and `SMTO_ABORTIFHUNG`, on worker threads. A plain `SendMessage(BM_CLICK)` on Exit once made the client open its own "Abort flight?" box from inside the handler, and both programs froze. The client's message boxes are found, spoken once, and answered from the Client tab.
3. **The Flying page's figures come from the simulator** (`WithSimFigures`), never OCR. Its small grey font is misread ("Distance 20.8" for 260.8), and a wrong number is worse than none. A figure the sim cannot give (the client's landing weight) is marked as read from the screen.
4. **The Confirm Flight "Change" buttons offload passengers or cargo** to fit the maximum take-off weight, and only Back then Fly! undoes them. They keep their "Offload …" names and their confirmation.
5. **Background speech is queued**, never interrupting: events, warnings, client questions and the report. Only the result of something the pilot just pressed is spoken at once.
6. **An API key works only for the airline that created it.** BVI virtual's key is built in (`FsaDefaults.ApiKey`) by its owner's decision, but never in the source: the release workflow adds it from the `FSA_API_KEY` secret as assembly metadata, and a local build from the git-ignored `fsa_api_key.txt`. It only reads airline data, booking needs the pilot's own sign-in, and it can be revoked and replaced in Settings without a new build. Never log the key or the password. The password is stored only DPAPI-protected (`FsaSecret`).
7. **Website tables are read by their own header row** (`FsaPackageParser`). Cells are unclosed and columns vary between tables. A package load or release is verified through the API afterwards, never trusted from the returned page.
8. **The ready check before Fly! says nothing when everything matches**, and nothing when there is nothing to compare. A box shown on every flight trains the pilot to dismiss it unread.
9. **The charter list never defaults to row 0** (`FsaCharterPick`). It starts on the aircraft asked for, then the previous choice, then the sim's ICAO type, else nothing. A refresh that jumped to row 0 once booked an A350 pilot onto an A320.

10. **The Flight tab is the one place a flight is booked, and it follows the flight.** Booking choices show only with no flight booked (one booking at a time); every booking button elsewhere (Fleet, Packages, the trip back) leads there through `ShowBook`, which refuses out loud while a flight is booked. The stage changes only after the pilot's own action or a client event that already speaks, so moving the page adds no announcement; focus left on a section that disappears goes to the status box. Packages, Brief me, weather, the runway suggestion, Plan in SimBrief and Cancel stay on the booked flight.
11. **A SimBrief plan matches a scheduled flight by its two airports, never its flight number** (`FsaPlanMatch.ScheduledFlights`). Pilots dispatch everything under one callsign (BVI's owner always plans as BVI2DW). For the same reason a new route takes the website's suggested next number, not the plan's.
12. **Every action that uses the SimBrief plan fetches it again first** (`FreshPlanAsync`). A new plan for other airports updates the page and stops, saying so: the buttons the pilot pressed were about the old one.
13. **Add to schedule appears only for a pilot who may add routes, and only when the route is not already flown** by any flight number. Permission is the website's own: the Insert Route form (`status=route_insert`) is on the page or it is not (`FsaRouteInsertParser.ParseForm`). Unknown (the page could not be read) shows the button, and pressing it says why. The schedule is read again just before adding. Adding is two posts, measured live 2026-11-28 (BVI3479 KBOS-CYHZ): the route, then the ticket price page with every value in hidden fields; "Flight added" is success. Defaults follow BVI's schedule as it is (3,616 of 3,625 routes are all aircraft, all fleets, sim rate 16, daily).
14. **"Earned for the airline" is the report's `income`, as it stands**: exactly the "Flight revenue" the airline's own Finances, Transactions page credits for that flight (631,425 v$ for report 4727473, checked 2026-11-28), multiplier included. A first version divided it by the airline's `multiplier` (to getReportDetail's smaller `profit`) and showed every airline figure 25 times too small; never divide it again. Biggest earner ranks this, not the pilot's own pay (`salary`), which appears only as the "Paid to pilots" total. Every line names a pilot, and the pilot's own place always says what it takes to move up.
16. **The bank is the airline's own Finances, Transactions page, summed over the period** (`FsaBankParser`): its times are UTC and its "Flight revenue" rows equal the flight reports' income to the v$ (64,893,900 for 23-28 Nov 2026), so the leaderboard's "Earned for the airline" and the bank agree. The page gives no year, so each row takes the newest date not after the row above it. The section is hidden for a pilot whose account cannot open the finances.
15. **The updater never copies until every check has passed**: a GitHub download address only, GitHub's SHA-256 when the release reports one, the zip holding FSACompanion.exe, and a folder the app may write to (refused before downloading otherwise). The copy happens in a hidden PowerShell hand-over after the app closes, and the app is started again even when the copy fails, so a pilot is never left without it. Settings live in %APPDATA% and are never part of an update. Only versions that have the updater update themselves: 1.0.4 and earlier only announce a new release.

17. **While flying, the Flight tab is the In flight view, not the client's Flying page** (`FsaInFlight`, `FsAirlinesService.InFlight`, `SetInFlightView`). The client's Flying page is its debug read-out (speeds, altitudes, gear) and the aircraft already says all of that; what a pilot needs mid-flight is the phase, what has been recorded against them, what they were warned about, and how far to go. Penalties come from the Flying page's own list when it has been read and lists any (the client's record, what reaches the report), otherwise from its log; the two word a penalty differently, so they are never merged (the log does carry them: `[CBlackbox] Event logged: Penalty - Hard landing`, a real log 2026-11-21, logged in the same second as the touchdown). The Flying page's destination replaces the booked one only after the Divert page was open this flight, because one misread letter is another real airport (LFPG, LFPC). Any other client page during a flight (Divert, fuel, report) still shows in full, since the pilot works it. The view needs the booked flight, so without an FS Airlines sign-in the client's page shows as before. Once landed, the touchdown rate (the log's "Touchdown VS" average, the report's own figure) LEADS both the status line and the list, and stays until the report is uploaded: the client's window can drop it after the parking brake is set. When the client is found mid-flight, the log already written (today's file up to where following began, after the previous day's) is read back for the flight's phase, touchdown and penalties (`FsaLogParser.FlightSoFar`, `RestoreFlightFromLogAsync`), silently, and only when the website says this pilot has a flight in progress (`getActiveFlights`) and the live log has not started one since: a flight the log never finished (a client closed mid-flight) must not be taken for this one.

## Not yet verified

- The In flight view has not been seen through a whole flight: the penalty list's OCR, the order of the client's buttons on the Flying page, and the destination after a diversion.

- The Flight tab's flying and after-the-flight stages, and the trip back, have not been seen through a whole flight.
- Add to schedule through the app's own window: the website posts it makes were proven by hand the same day, the window itself not yet.
- The self-updater has run only against scratch folders; the first real update is the release after the one that brings it.

- The client's fuel pages for fueling methods Simple and Standard, the report page and the divert page have not been captured.
- How long an FS Airlines sign-in token lasts is undocumented. The API client signs in again when one is refused.

## Releasing

Push a tag `vX.Y.Z` with the version also set in `src/FsaCompanion/FsaCompanion.csproj`. `.github/workflows/release.yml` runs the tests, publishes a self-contained win-x64 build (no .NET install needed) and attaches `FSACompanion-vX.Y.Z.zip` to a GitHub release.
