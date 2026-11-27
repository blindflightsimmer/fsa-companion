# FSA Companion

FSA Companion makes FS Airlines usable with a screen reader. It runs beside the FSAirlines client and Microsoft Flight Simulator, reads the client to you, speaks what happens during your flight, warns you before FS Airlines penalizes you, and brings the airline's website into one accessible window: your booked flight, booking flights and charters, cargo packages, the fleet, your reports and your career.

It works with NVDA, JAWS and other screen readers, or with Windows speech. It supports Microsoft Flight Simulator 2020 and 2024.

FSA Companion never changes the FSAirlines client and never sends anything in its place. It reads what the client shows and presses its buttons, the way you would with a mouse, so your flights are tracked and rated exactly as normal.

## Contents

- [Download and install](#download-and-install)
- [First start](#first-start)
- [The keys](#the-keys)
- [What you will hear](#what-you-will-hear)
- [The window](#the-window)
- [Settings](#settings)
- [The navigation database](#the-navigation-database)
- [If something goes wrong](#if-something-goes-wrong)
- [For developers](#for-developers)

## Download and install

1. Go to the [latest release](https://github.com/blindflightsimmer/fsa-companion/releases/latest).
2. Under Assets, download the file whose name starts with **FSACompanion** and ends in **.zip**.
3. Right-click the zip file and choose **Extract All**. Put it somewhere you can write to, for example your Documents folder. Do not put it in Program Files.
4. Open the extracted folder and run **FSACompanion.exe**.

Nothing else needs installing: everything it needs is in the folder. Windows SmartScreen may warn about an unrecognised app the first time. Choose **More info**, then **Run anyway**.

To update, download the new zip and extract it over the old folder. Your settings are kept separately, so nothing is lost. FSA Companion tells you when a new version is out.

## First start

The first time it runs, FSA Companion opens Settings so you can sign in:

1. On the **FS Airlines** tab, type your FS Airlines username and password. They are only needed for the website parts: your booked flight, booking, packages, fleet, reports and career. The password is stored encrypted, so only your Windows account can read it.
2. Press **Test connection and sign-in**. The status box below it says which airline it reached and whether your sign-in worked.
3. Press OK.

FSA Companion comes set up for the BVI virtual airline. To use it with another airline, see [Settings](#settings).

## The keys

These work from any program, including the simulator:

| Key | What it does |
|---|---|
| Ctrl+Alt+Shift+A | Bring the FSA Companion window forward |
| Ctrl+Alt+Shift+S | Say the status: whether the client is running, whether the simulator is connected, the client's page, the flight state, any penalties so far, and your booked flight |

Inside the window:

| Key | What it does |
|---|---|
| Ctrl+Tab and Ctrl+Shift+Tab | Move between the tabs |
| F5 | Refresh the current tab |
| Ctrl+Comma | Open Settings |
| F1 | Open this guide in your browser. It is a plain page with a heading for every section, so press H to move between them. It works offline. |
| Escape | Minimize the window. FSA Companion keeps running |
| Alt+F4 | Quit FSA Companion (also File, Exit) |

While it is minimized, FSA Companion keeps speaking your flight's events and warning before penalties, and the global keys still work. Keep it running for the whole flight: minimize it with Escape rather than closing it.

If another program already uses one of the global keys, FSA Companion tells you when it starts. You can turn the global keys off on the General tab of Settings.

## What you will hear

While the FSAirlines client runs, FSA Companion says *"FS Airlines client connected."* Then, during a flight:

- *"FS Airlines flight started."*, then each phase as the client records it: *"FS Airlines: Taxi."*, *"FS Airlines: Climb."* and so on;
- your touchdown rate as FS Airlines measured it, for example *"FS Airlines touchdown rate 497 feet per minute."*, with *"That counts as a hard landing."* above 600;
- any penalty the client shows, for example *"FS Airlines penalty: Hard landing."*;
- *"End flight is available in the FS Airlines client."* once you can end the flight;
- *"FS Airlines report uploaded."*, then the report itself: the rating and every penalty or event;
- a question the client asks, such as *"FS Airlines client asks: Abort flight?"*, which you answer from the Client tab.

Before the client penalizes you, FSA Companion warns you about:

- taxiing above 25 knots. FS Airlines penalizes more than a minute of it, so you are warned after 15 seconds and again after 45;
- more than 250 knots below 10,000 feet (300 knots for a heavy jet in its first 30 minutes);
- flying below 500 feet above the ground more than 5 miles from both airports. This one needs a navigation database (see [Settings](#settings));
- a sim rate above the route's limit. Going over too often aborts the flight;
- fuel going up during the flight, which the client treats as refueling in flight;
- the parking brake not being set once you have stopped after landing.

The warnings need the simulator. FSA Companion connects to it by itself whenever it is running.

## The window

The window has seven tabs. Move between them with Ctrl+Tab.

### Client

The Client tab shows the FSAirlines client's current page: its title, every line it shows, and your pilot details. Below them are the client's own buttons, boxes and dropdowns with proper names, each named after the line it sits on. Pressing one presses the client's. When the client moves to a new page, the cursor moves to the new page's lines.

- On **Confirm Flight**, the client's two Change buttons become *Offload passengers to fit maximum take-off weight* and *Offload cargo to fit maximum take-off weight*. They remove passengers or cargo at once. Only going Back and pressing Fly! again undoes that, so you are asked first.
- **Fly!** first checks your aircraft against the booking: the aircraft type, being at the departure airport, the fuel, the zero fuel weight and the maximum take-off weight. If something does not match, one box lists it. OK presses Fly! anyway, Cancel does not. When everything matches you hear nothing.
- On the **Flying** page, figures such as speed, altitude and fuel come from the simulator, because the client's small print cannot be read reliably.
- On the **divert** page, a list of the nearest airports appears, with their distance and longest runway, and a button that types your choice into the client. This needs a navigation database.
- When the client asks a question, it appears at the top of the controls with its buttons.

FSA Companion also gives the client's own window proper labels, so its buttons and check boxes make sense if you use it directly.

### My flight

The My flight tab shows your booked flight, or the one in progress: the route, times, aircraft and registration, passengers, cargo and any packages on board. Below it is the briefing from the FS Airlines website: estimated fuel, passengers by class, weights, and the destination's frequencies and runways.

The buttons are:

- **Brief me**: the flight in one sentence;
- **Weather at both airports**;
- **Plan in SimBrief**: opens SimBrief with the flight filled in;
- **Suggest landing runway**: the runway at your destination with the most headwind from its current weather. An ILS breaks a tie, and with a calm wind it picks the ILS or longest runway. This needs a navigation database;
- **Load packages for this flight**;
- **Unload my packages**;
- **Refresh**;
- **Cancel booking**: FS Airlines charges a fine. If you loaded packages onto the aircraft, you are offered the chance to unload them first.

### Book

The Book tab books either a flight from the airline's schedule or a charter. The first thing on the tab is **Flight type**: choose **Scheduled flight** or **Charter**, and the rest of the tab shows only that kind of booking, with its own status box. It starts on Scheduled flight. F5 refreshes whichever one is showing.

**Scheduled flight** lists the airline's flights you can book from where you are. Filter them by departure, destination, country, flight length and the days they operate. Press Book, or Enter on a flight, choose from the aircraft actually available, and the flight is booked. **Move me to the departure airport** moves you there, after telling you the cost.

**Charter** books a flight of your own. The Aircraft list fills in by itself with the airline's aircraft at your airport. If one of them is the same type as the aircraft loaded in the simulator, it is already selected. Otherwise nothing is selected and you choose one. **Refresh charter aircraft list** reads the list again and keeps your choice. Type the destination's ICAO code; the airport's name appears as you type when you have a navigation database. You can also limit the passengers or cargo. You hear a summary, including the aircraft's registration and type, and the charter is booked only when you say Yes.

### Packages

FS Airlines has paid cargo packages waiting at airports. The Packages tab lists every destination with packages waiting at your airport, with the distance, bearing, number of packages and their weight. Sort by most weight, most packages or nearest, and limit the distance.

- **Show packages** (or Enter) lists each package's size, whether it is priority, and its pay.
- **Load packages onto an aircraft** fills an aircraft with the best paying packages that fit it, priority ones first, after you confirm.
- **Charter there** opens the Book tab on Charter with that destination filled in.

### Fleet

The Fleet tab lists the airline's aircraft by exact type, for example Airbus A350-900ULR, with where each is parked and its condition. Filter by fleet, type, location and condition, or search. **Aircraft details** (or Enter) gives the type's weights, range and speeds, and that aircraft's cabin layout and condition. You can also show flights from an aircraft's airport (the Book tab on Scheduled flight), charter with it (the Book tab on Charter, with that aircraft selected), or move to it.

### Reports

The Reports tab lists your recent flights. Press Enter on one to open it with its rating, penalties, touchdown, fuel and pay.

### Career

The Career tab shows your rank, rating, flights, hours, average rating, and the distance, passengers, cargo and packages you have carried.

## Settings

Open Settings with **File, Settings** or Ctrl+Comma.

### FS Airlines tab

- **Speak FS Airlines flight events**: the phases, touchdown and report.
- **Warn before FS Airlines penalties**.
- **Speak the flight report after it is uploaded**.
- **Fix the FS Airlines client's screen reader labels**.
- **Airline ID** and **Airline API key**. Leave both blank for BVI virtual. To use another airline, type its ID and an API key from that airline. An airline's administrator creates keys in the airline's settings on the FS Airlines website, under Api Key Management. Ask for a developer key. A key only works for the airline that created it.
- Your FS Airlines **username** and **password**, and the **Test connection and sign-in** button.

### General tab

- **Speech output**: your screen reader, or Windows speech.
- **Use the global hotkeys**: Ctrl+Alt+Shift+A and Ctrl+Alt+Shift+S.
- **Check for a new version when FSA Companion starts**: on by default. When a newer version is out, you hear *"FSA Companion 1.0.4 is available. Help, Check for updates opens the download page."* Nothing is sent about you; it only asks GitHub for the latest version number. **Help, Check for updates** checks at any time and offers to open the download page.
- **Navigation database**: optional. With one, airports are named instead of shown as codes, and you get the landing-runway suggestion, the nearby-airport list when diverting, and the low-altitude warning. FSA Companion finds the database MSFS Blind Assist builds by itself, so you only need this box if yours is somewhere else. Without one, everything else works normally.

## The navigation database

A navigation database is optional. FSA Companion uses the one [MSFS Blind Assist](https://github.com/oasis1701/msfs-blind-assist) builds, so if you use MSFS Blind Assist and have built its airport database, there is nothing to do: FSA Companion finds it by itself, for whichever simulator is running.

With it, you get:

- airport names instead of bare codes, in every list;
- the landing-runway suggestion on the My flight tab;
- the list of nearby airports on the client's divert page;
- the warning for flying low away from both airports.

Without it, everything else works normally. If your database is somewhere unusual, choose it on the General tab of Settings.

## If something goes wrong

- **The Client tab says the client is not running.** Start the FSAirlines client. FSA Companion finds it within a few seconds.
- **"Windows English text recognition is not installed."** FSA Companion reads the client with Windows' own text recognition, which needs English. Open Windows Settings, Time and language, Language and region, and add English (United States). Or, in PowerShell opened as administrator, run `Add-WindowsCapability -Online -Name Language.OCR~~~en-US~0.0.1.0`. Then restart FSA Companion.
- **"Could not read the FS Airlines client's window."** Make sure the client's window is not minimized.
- **The website tabs say to sign in.** Enter your username and password on the FS Airlines tab of Settings and press Test connection and sign-in.
- **"FS Airlines refused the airline's key."** The key has been replaced or is for another airline. Ask the airline for a new developer key and enter it in Settings.
- **No penalty warnings.** They need the simulator. Ctrl+Alt+Shift+S says whether it is connected.
- **Something else seems wrong.** Choose **File, Open the log folder** and send the file companion.log to whoever helps you. Your key and password are never written to it. All of FSA Companion's files live in %APPDATA%\FSACompanion.

## For developers

FSA Companion is C#, .NET 10 and Windows Forms. It includes code from [MSFS Blind Assist](https://github.com/oasis1701/msfs-blind-assist) (speech, accessible controls) and is licensed under the GNU GPL version 3, like MSFS Blind Assist.

- Build: `dotnet build FsaCompanion.slnx -c Release`
- Test: `dotnet test tests/FsaCompanion.Tests/FsaCompanion.Tests.csproj`
- Release: push a tag such as `v1.0.4`. The release workflow builds a self-contained package and attaches the zip to a GitHub release.
- The built-in BVI virtual key is not in the source. The release workflow adds it from the repository secret `FSA_API_KEY`. For a local build, put the key alone in a file called `fsa_api_key.txt` beside the solution (it is git-ignored). A build without either has no built-in key, so it needs one entered in Settings.

The rules the code follows are in [docs/design.md](docs/design.md).
