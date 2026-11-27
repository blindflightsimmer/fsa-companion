# FSA Companion — how it works and the rules it keeps

This is the developer's map of FSA Companion. The user guide is the [README](../README.md).

FS Airlines support lives only here. It is not, and will not be, part of MSFS Blind Assist (BA), where it was first written before moving out. The FS Airlines code under `src/FsaCompanion/Services/` and `src/FsaCompanion/Forms/FsAirlinesForm*.cs` is BA's, with its namespaces changed; everything BA provided around it is replaced by a small piece of this project's own.

## Layout

| Folder | What is in it |
|---|---|
| `Services/` | The FS Airlines code: the client reader (`FsaClientWindow`, `FsaOcr`, `FsaPageBuilder`), the log watcher (`FsaLogWatcher`, `FsaLogParser`), the penalty guard (`FsaPenaltyGuard`), the API and website (`FsaApiClient`, `FsaWebsite`, `FsaPackages`), the ready check, the runway picker, and `FsAirlinesService`, which ties them together |
| `Forms/` | The main window (`FsAirlinesForm`, its tabs, and `FsAirlinesForm.App.cs` for the menu and the runway suggestion), Settings (`SettingsForm` + `FsAirlinesPanel`) |
| `Sim/` | `SimConnectManager`: its own SimConnect link. It sends the guard's 1 Hz frame and the aircraft's ICAO type (ATC MODEL), and connects and reconnects by itself |
| `NavData/` | `NavDatabase`: read-only access to a Little Navmap-schema database (the one BA builds with navdatareader). Optional |
| `Accessibility/` | Speech, copied from BA: NVDA's controller client, Tolk for other screen readers, Windows speech as the fallback, and a 900 ms queue |
| `Infrastructure/` | Settings (`%APPDATA%\FSACompanion\settings.json`), the log (`logs\companion.log`), paths |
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

## Not yet verified

- The client's fuel pages for fueling methods Simple and Standard, the report page and the divert page have not been captured.
- Whether the client's debug log ever carries `Penalty - …` lines is unconfirmed. The Flying-page scan covers penalties either way.
- How long an FS Airlines sign-in token lasts is undocumented. The API client signs in again when one is refused.

## Releasing

Push a tag `vX.Y.Z` with the version also set in `src/FsaCompanion/FsaCompanion.csproj`. `.github/workflows/release.yml` runs the tests, publishes a self-contained win-x64 build (no .NET install needed) and attaches `FSACompanion-vX.Y.Z.zip` to a GitHub release.
