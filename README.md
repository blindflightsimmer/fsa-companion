# FSA Companion

FSA Companion makes FS Airlines usable with a screen reader. It runs beside the FSAirlines client and Microsoft Flight Simulator, reads the client to you, speaks what happens during your flight, warns you before FS Airlines penalizes you, and brings the airline's website into one accessible window: booking from your SimBrief plan, the schedule or a charter, your booked flight, the airline's big hitters, cargo packages, the fleet, your reports and your career.

It works with NVDA, JAWS and other screen readers, or with Windows speech. It supports Microsoft Flight Simulator 2020 and 2024.

FSA Companion never changes the FSAirlines client and never sends anything in its place. It reads what the client shows and presses its buttons, the way you would with a mouse, so your flights are tracked and rated exactly as normal.

## Contents

- [Download and install](#download-and-install)
- [First start](#first-start)
- [The keys](#the-keys)
- [Training for new pilots](#training-for-new-pilots)
- [What you will hear](#what-you-will-hear)
- [The window](#the-window)
- [Stand suggestions](#stand-suggestions)
- [Challenges](#challenges)
- [Rosters](#rosters)
- [Tours](#tours)
- [Crew-centre messages](#crew-centre-messages)
- [ACARS messages](#acars-messages)
- [Destination weather](#destination-weather)
- [Wrapped](#wrapped)
- [On time](#on-time)
- [Packages, cargo and your weights](#packages-cargo-and-your-weights)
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

FSA Companion updates itself. When a new version is out, it asks when it starts, in a window that lists what has changed in every version newer than yours (arrow through the list, then choose **Update now** or **Later**). Update now downloads the update, closes, and starts again by itself, then says *"FSA Companion updated to version …"*. Your settings are kept separately, so nothing is lost. To update by hand instead, download the new zip and extract it over the old folder.

## First start

The first time it runs, FSA Companion opens Settings so you can sign in:

1. On the **FS Airlines** tab, type your FS Airlines username and password. They are only needed for the website parts: your booked flight, booking, packages, fleet, reports and career. The password is stored encrypted, so only your Windows account can read it.
2. Press **Test connection and sign-in**. The status box below it says which airline it reached and whether your sign-in worked.
3. To book from your SimBrief plans, type your **SimBrief username** too.
4. Press OK.

FSA Companion comes set up for the BVI virtual airline. To use it with another airline, see [Settings](#settings).

### Training for new pilots

If you sign in and have never flown a flight with the airline, FSA Companion opens a welcome window once it has started. The training flights are the ones the airline marks as training in its schedule: Heathrow to Frankfurt and back, and Atlanta to Miami and back. It explains that new pilots fly two training flights and need a 100 percent rating on both to be promoted, and that finishing them means you have read the airline's policy (**Read the policy** opens it). Below that are the airline's training flights, read from its schedule, each saying which aircraft is waiting at its departure, preferring the training fleet's jets, and whether you would need to move there first. Pick one and press **Start training with this flight** (or Enter): FSA Companion offers to move you to its departure airport and tells you the cost, opens the aircraft list with that aircraft chosen, books the flight, and asks whether to plan it in SimBrief. Training flights are flown in the airline's training aircraft, so the list shows the training aircraft waiting at each departure and the aircraft list offers only those.

After a training flight, the debrief has a **Training** section saying how it went, and a **Next training flight** button. Press it and the training window opens with the way back first (one window at a time: it never opens on top of the debrief), for example *"Well done, Sam: BVI0103, Heathrow to Frankfurt, scored 100 percent. One training flight to go."* and then *"Next, the way back: BVI0104, Frankfurt to Heathrow, is first in the list below. N0245PG is waiting there."* A training flight under 100 percent does not count, and the window says so. When the second training flight at 100 percent comes in, you hear the congratulations, and they lead the debrief: you have completed training in FSA Companion, and you are asked to confirm with a manager that your training is complete so they can promote you on FS Airlines. From then on everything is open to you in FSA Companion. Until then, **Flight suggestions** shows only the training flights, the way back first.

Your rank on FS Airlines has the last word: once it is above the airline's training rank, FSA Companion knows training is over, whatever your flights say. While it is still the training rank, training goes on until two training flights have scored 100 percent.

**Later** closes it; it comes back at the next start until you have finished training, unless you tick **Do not show this again**. **Help, Training flights** opens it at any time. If FSA Companion is not the window in front, it is spoken instead and the window waits until you bring FSA Companion up.

### The FS Airlines client starts and hides by itself

When FSA Companion starts, it also starts the FSAirlines client, logs it in, sets it to read the fuel you load, and hides it in the system tray, so you never have to deal with its window:

- **Logging in**: FSA Companion turns on the client's own *Automatic login at startup*. That needs the client to have saved your login, which it does after you have logged in to it once. If the client is still waiting at its login page 20 seconds after starting, FSA Companion shows it and tells you, so you can log in there.
- **Fuel**: FSA Companion sets the client's *Aircraft fueling method* to *Read Only*, so you load fuel with the aircraft itself (its tablet or fuel menu) and the client reads what is in the tanks. On *Standard* the client tries to put the fuel in for you, and airliner add-ons such as the Fenix A320 ignore it: the fuel never changes, and nothing tells you. This only happens when FSA Companion starts the client; if you start the client yourself, set Read Only in its Options page.
- **Autosave off**: FSA Companion sets the client's own autosave (its *Enable autosave* option) to *None*, as a precaution. It dates from when the client was freezing in the air and the cause was not known; the cause has since been found and fixed (see Kept tracking, below), and the setting stays only as a precaution. If the client is already running with autosave on when FSA Companion starts, you hear so once. The cost: without autosave, *Continue Flight* after an abort has nothing to continue from. This only happens when FSA Companion starts the client; turn it off in [Settings](#fs-airlines-tab) if you want autosave back.
- **Hidden, not closed**: the client keeps running, off the screen and off the taskbar (and FSA Companion tells Windows not to slow it down for being out of sight), and FSA Companion reads it and presses its buttons exactly as before: its pages, its penalties, Fly!, End flight, and the automatic exit after a hard landing.
- **Kept tracking**: the client tracks your flight in between the window messages Windows sends it, and it can get stuck waiting for a message that never comes. On screen that lasts a moment; hidden, it used to last 2 to 30 minutes, and the flight was usually lost when it woke up. What sets it off is FSA Companion picturing the client's window to read it (reproduced: a hidden client left alone never stalled, and stalled within a few pictures every time). So FSA Companion now sends the client a harmless empty message straight after every picture and four times a second besides, and it cannot wait longer than a quarter of a second. If the client ever does go silent in flight for 20 seconds, you hear *"The FS Airlines client has stopped tracking. Hold your altitude if you can"*: a climb or descent it does not see is what makes it abort the flight when it wakes. You hear again when it is tracking.
- **Closing FSA Companion during a flight**: because FSA Companion is what keeps the client tracking, it asks before closing while a flight is being tracked (No is the default). If you close it anyway, the client is put back on the desktop, where its own repaints keep it going as they did before FSA Companion existed.
- **The client's own messages**: a message box of the client's is read to you and shown on the Flight tab with its buttons. While a message is up the client does nothing else, so a message with only an OK button is pressed for you after a minute, and you are told; a question with a choice is never answered for you, but you are reminded every three minutes until you answer it. The client's *Flight Aborted* message ends the flight in FSA Companion at once, so nothing more is announced for a flight that is no longer tracked.
- **Getting it back**: **File, Show the FS Airlines client** in FSA Companion, or the client's icon in the system tray: press Windows+B, arrow to *FS Airlines client, hidden by FSA Companion*, press Enter or the Applications key to open its menu, and choose **Show the FS Airlines client**. **File, Hide the FS Airlines client** hides it again.
- When FSA Companion closes, the client stays hidden, ready for next time. Every time FSA Companion starts, it checks for the client: it starts it if it is not running, or picks up the hidden one and keeps it in the tray. While FSA Companion is closed, start it again to show the client.

Each of these can be turned off in [Settings](#fs-airlines-tab).

## The keys

These work from any program, including the simulator. They are the standard keys; you can choose others on the [General tab](#general-tab) of Settings:

| Key | What it does |
|---|---|
| Ctrl+Alt+Shift+A | Bring the FSA Companion window forward |
| Ctrl+Alt+Shift+S | Say the status: whether the client is running, whether the simulator is connected, the client's page, the flight state, any penalties so far, and your booked flight |
| Ctrl+Alt+Shift+R | Read an ACARS message in full: the oldest one you have not read, and how many more are new; with nothing new, the newest, and pressed again within 30 seconds, the one before it. See [ACARS messages](#acars-messages) |

Inside the window:

| Key | What it does |
|---|---|
| Ctrl+Tab and Ctrl+Shift+Tab | Move between the tabs |
| F5 | Refresh the current tab |
| Ctrl+C in a list | Copy the line you are on |
| Ctrl+A, then Ctrl+C, in a list | Copy the whole list, to paste it into a message. The Applications key (or Shift+F10) offers both |
| Ctrl+Comma | Open Settings |
| F1 | Open this guide in your browser. It is a plain page with a heading for every section, so press H to move between them. It works offline. The airline's own rules are in **Help, BVI virtual policy**, a page of the same kind. |
| Escape | Minimize the window. FSA Companion keeps running |
| Alt+F4 | Quit FSA Companion (also File, Exit) |

While it is minimized, FSA Companion keeps speaking your flight's events and warning before penalties, and the global keys still work. Keep it running for the whole flight: minimize it with Escape rather than closing it.

If another program already uses one of the global keys, FSA Companion tells you when it starts. You can turn the global keys off on the General tab of Settings.

### Finding a line in a pick list

When FSA Companion asks you to choose from a list in its own window (an aircraft, a flight, a destination) and the list has eight lines or more, the window has a **Find** box.

- The window opens on the list, as before. Arrow to a line and press Enter, or type a letter to jump to the next line that starts with it.
- Press Shift+Tab once to reach the Find box (or Alt+F). Type part of what you are looking for, for example a registration, an aircraft type or an airport code. A moment after you stop typing, the list holds only the lines that contain it. Several words narrow it further: "320 EGLL" keeps the lines that contain both. Capital letters do not matter.
- Press Down arrow to go from the Find box into the list. Your screen reader reads the list's name, how many lines are left, and the line you are on. Nothing is spoken while you type.
- If nothing matches, the list has the single line "No matches". Enter does nothing on that line.
- Press Escape in the Find box to empty it and get the whole list back. Press Escape again, with the box empty, to cancel the window.
- Enter in the Find box chooses the line the list is on, which is the first match unless you moved.

### Step numbers in booking questions

Booking often asks several questions one after another, each in its own window: where from, which flight, whether to move, which aircraft, whether to plan it in SimBrief. Each window's title starts with its step, for example "Step 3: Aircraft for BVI123", so if you are interrupted you can tell where you are: your screen reader reads the title when the window opens, and again with its read-title key (NVDA+T in NVDA, Insert+T in JAWS). There is no "of" total, because how many questions follow depends on your answers. A question asked on its own, outside such a chain, has no step number.

Where a rule matters for the questions that follow (a challenge that only counts in one aircraft type, a tour's leg), it is the first line of the next list, above the choices, and your screen reader reads it when that window opens. Arrow up to it to read it again. It is not one of the choices.

## What you will hear

When FSA Companion starts, it tells you your pilot location on FS Airlines and who leads the airline's standings this week, for example *"Pilot location is East Midlands, EGNX. Congratulations Robin, leading the standings this week!"* If you lead, it congratulates you. The standings are the Airline tab's: most time in the air since Monday. You can turn this off in Settings, General tab.

While the FSAirlines client runs, FSA Companion says *"FS Airlines client connected."* Then, during a flight:

- *"FS Airlines flight started."*, then each phase as the client records it: *"FS Airlines: Taxi."*, *"FS Airlines: Climb."* and so on. Climb, Cruise and Descent are spoken only once the client has kept one for 30 seconds: when you are roughly level, for example on an approach, the client switches between them every few seconds, and that is not read out;
- your touchdown rate as FS Airlines measured it, for example *"FS Airlines touchdown rate 497 feet per minute."*, with *"That counts as a hard landing."* above 600;
- any penalty the client shows, for example *"FS Airlines penalty: Hard landing."*;
- *"End flight is available in the FS Airlines client."* once you can end the flight;
- *"FS Airlines report uploaded."*, then the report itself: the rating and every penalty or event;
- another pilot's report as their flight comes in, and, when it completed a challenge, for example *"Gus Pacleb has completed the Christmas Run challenge."* (see [Challenges](#challenges));
- a question the client asks, such as *"FS Airlines client asks: Abort flight?"*, which you answer on the Flight tab;
- an ACARS message arriving: a short chime and its type only, for example *"ACARS: final load sheet, takeoff data and departure weather received."* or *"ACARS: landing report."* The message itself is in the ACARS list on the Flight tab: see [ACARS messages](#acars-messages).

Before the client penalizes you, FSA Companion warns you about:

- taxiing above 25 knots. FS Airlines penalizes more than a minute of it, so you are warned after 15 seconds and again after 45;
- flying faster than 260 knots below 10,000 feet. FS Airlines allows 10 knots over the 250 limit and penalizes a full minute above 260, so you are warned after 15 seconds and again after 45. Once you press the client's **High Speed Approved** (only when ATC clears you), the speed warnings stop for the flight;
- flying below 500 feet above the ground more than 5 miles from both airports. This one needs a navigation database (see [Settings](#settings));
- a sim rate above the route's limit. Going over too often aborts the flight;
- fuel going up during the flight, which the client treats as refueling in flight;
- the parking brake not being set once you have been stopped for a minute after landing, and again at the next such stop if you taxi on.

The warnings need the simulator. FSA Companion connects to it by itself whenever it is running.

FSA Companion suggests a parking stand at both ends of your flight and checks it against VATSIM. You hear the departure stand once, when it is first suggested, for example *"Suggested departure stand at Dublin Intl, EIDW: L 407, Gate Medium with jetway, free on VATSIM."* The arrival stand comes as an ACARS message before the top of descent, and again only if someone takes it before you get there. See [Stand suggestions](#stand-suggestions).

When another pilot of the airline starts a flight or lands, FSA Companion says so, for example *"Robin Kipp has started BVI3480, Boston to Hong Kong, A350-900."* and *"Robin Kipp has landed in Hong Kong."* If a flight stops part-way and FS Airlines books it again, you hear *"Robin Kipp's flight BVI3480 to Hong Kong stopped before landing and is back in the hangar."* Pilots already flying when FSA Companion starts are not announced, and your own flight never is. Turn this off in Settings, General tab. A minute or so after a landing, the pilot's report is spoken too: see [The friendly competition](#the-friendly-competition). With that report turned on, the *"has landed"* line is left out, because the report says it.

### The airline's policy

FSA Companion applies BVI virtual's policy for you (read it in full under **Help, BVI virtual policy**).

**Flights that must not be submitted.** A landing harder than 800 feet per minute, or one of these FS Airlines penalties: wrong airport, crash, very hard landing, gear up landing, water landing, serious ground accident, exhausted fuel supply. When FS Airlines records one:

1. You hear why, for example *"The touchdown of 850 feet per minute was harder than the airline's limit of 800, so under the airline's policy this flight must not be submitted. FSA Companion is exiting the FS Airlines client now. Your booking is kept."* This is spoken even if flight events are turned off.
2. At once, FSA Companion presses the client's Exit and answers OK to its question (*Confirm to abort the flight*). It does not wait for you to slow down, because the client has been known to submit a report by itself. This is the same for a hard landing and for every penalty in the list, in the landing roll or in the air. Keep flying the aircraft: only the FS Airlines client closes, never the simulator.
3. You hear *"FSA Companion exited the FS Airlines client because FS Airlines gave a wrong airport penalty. The flight was not submitted. Your booking is kept. FSA Companion is starting the client again, and deletes the aborted flight if the client has saved it, so you can fly it again from KBOS."* The same message appears in a box the next time you bring up FSA Companion (never over the simulator, so it cannot take the keyboard away while you taxi), and the Flight tab's Status says it until the flight is settled.
4. FSA Companion starts the client again a few seconds later. If the client shows its aborted-flight page, FSA Companion presses **Delete Flight** for you and you hear *"The flight that was not submitted has been deleted in the FS Airlines client, so your booking is back in the hangar at KBOS. Press Fly! when you are ready to fly it again."* If the client has nothing saved, you hear *"The FS Airlines client is running with no saved flight to settle. Your booking is kept: press Fly! when you are ready to fly it again."* If you have turned off **Start the FS Airlines client when FSA Companion starts**, start the client yourself; the saved flight is still deleted for you.

A flight that was exited this way cannot be carried on. **Continue Flight** refuses with the reason, and is greyed out in the client's own window. If the flight is under way again all the same, FSA Companion says *"This flight was continued, but … so it still must not be submitted"* and exits the client again.

While the flight must not be submitted, the End flight button in FSA Companion refuses, End flight is greyed out in the client's own window, and you are not told that End flight is available. If FSA Companion cannot exit the client, it says why and asks you to press Exit in the client and answer OK yourself. Do not end the flight. If a report is uploaded anyway, FSA Companion tells you to let the airline's staff know.

For BVI virtual these two rules are always on, at 800 feet per minute: they are the airline's, and cannot be switched off or changed in Settings.

**The policy check.** Once you have landed, the Flight tab starts with the policy's after-landing check, done for you: *"Policy check: nothing against the airline's policy. End the flight once parked with the parking brake set."*, or *"Policy check: do not submit this flight:"* followed by the reasons. A hard landing penalty under the limit, or a landing over the maximum landing weight, is mentioned there as well: the policy accepts the first only with a good reason, and says the second costs the airline. FSA Companion also says once when FS Airlines logs a landing over the maximum landing weight, with the figures: FS Airlines judges by its own maximum for the aircraft type, which can differ from your SimBrief airframe's and cannot be changed, so you hear its maximum, what your simulator had the aircraft at on touchdown, and by how much that was over, for example *"by 600 kg: your aircraft weighed 88,000 kg at touchdown, and FS Airlines' maximum for this aircraft is 87,400 kg."* When your simulator had it under, you hear that instead, and that FS Airlines counted a heavier weight than your simulator did. Every report in the Logbook, and Last flight, starts with the same check.

**Staying active.** The policy returns a pilot with no flight for 3 months to training. When that is a month away or less, FSA Companion says at start-up, at most once a day, when your last flight was and the date to fly by. This is spoken even if the start-up welcome is turned off.

The limit and the penalty exit can be changed or switched off in [Settings](#fs-airlines-tab).

## The window

The window has eight tabs: **Flight**, **Airline**, **Live flights**, **Packages**, **Fleet**, **Logbook**, **VATSIM** and **Tours**. Move between them with Ctrl+Tab. The window opens on Flight.

Every copy of FSA Companion shares the airline's one FS Airlines key, and FS Airlines allows that key only a few hundred requests a day between all of you. So FSA Companion keeps what it fetches for a while, even across restarts, and fetches again only when something has changed: you book, cancel, move, press Fly! or file a report. If something changed elsewhere, for example you booked on the FS Airlines website, press F5 or a tab's Refresh button to fetch it now.

### Flight

The Flight tab follows your flight, so it always shows what to do next. It starts with a **Status** box that says where you are: no flight booked, booked, or flying. What is below it changes with that. When you have a roster, **Your roster** comes straight after the status, whether a flight is booked or not (see [Rosters](#rosters)).

#### No flight booked: booking

The first thing below the status is **How do you want to book**. It has five choices: Find a flight, Flight suggestions, Challenges, Roster and My tours.

**Move me to an airport**, next to it, moves you anywhere without a flight or an aircraft in mind: type the airport's ICAO code, hear what the move costs, and answer Yes to move. If FS Airlines refuses the move, you hear why.

**Find a flight** is the one place to look for a flight and book it: the airline's scheduled flights, a charter, or the aircraft that can get you somewhere. It has:

- **From** and **To**. Each is a box you can choose from or type in. From starts on **My airport**; its list has **Any airport** and every airport the schedule flies from. To starts on **Any destination**; its list has the airports flown to from the airport in From. To use an airport that is not in the list (for a charter, say), type its four-letter ICAO code. What you type takes effect when you press Enter or move on with Tab, not on every key; Enter also says what was found.
- **Filters**: destination country, flight length, the days flights operate, and **Only flights I can book now**. That last one narrows your own airport to what FS Airlines will book there now; for Any airport or another airport you always see the whole schedule.
- **Flights**: the scheduled flights that match, each with its flight number, airports, flight time and the days it operates, for example *"BVI0090, Heathrow to Cesar Manrique Lanzarote, flight time about 3 hours 45 minutes, daily"*. Press Enter on one, or **Book selected flight**, to book it. With no flight to show, the list has one line saying what was found, the same as the Status box, for example *"The airline has no scheduled flight from EIDW to EFRO. Book a charter, or add it to the airline schedule."*, and Book selected flight and Estimate earnings are hidden.
- **Book a charter**: a charter between the airports in From and To (with From on Any airport, from where you are). It needs an airport in To.
- **Aircraft that can fly there**: see below. It needs an airport in To.
- **Add a new flight to the schedule**, for airline managers: see below.

Some ways to use it: leave From on My airport and arrow through the flights you can book now. Type KLAX in To with From on Any airport to see every flight into Los Angeles, from anywhere. Type both airports to see whether the airline flies between them, and book the flight or a charter.

A wrong code is named, for example *"KLA is not an airport code. Type the four-letter ICAO code, or choose from the list."*

Whichever way you book, the steps are then always in the same order:

1. **Which flight**: the one you chose in the list, or the charter.
2. **Your move**, only when the flight leaves from another airport than the one you are at: you hear the cost and answer Yes or No.
3. **The aircraft**: the airline's aircraft free at the departure that may fly it. If none is free there, you are offered one to move there, with its price.
4. **SimBrief airframe**, when you have a SimBrief username, SimBrief lists more than one airframe for the type, and you have not flown this aircraft before. With an aircraft you have flown before, the airframe you used with it last time is used without asking and the booking says which (*"SimBrief airframe: Fenix A320 CFM (SL), as last time with this aircraft"*); change it with **Change SimBrief airframe** in a charter's summary, or with the **SimBrief airframe** button on the Flight tab once the flight is booked. When asked: choose the airframe you fly this aircraft with, for example *"Fenix Simulations (MSFS) - A320 CFM (SL), A320-214, 180 seats, maximum zero fuel weight 61,000 kg, empty 43,862 kg"*. The list starts on the one you used last for this aircraft, or a best guess from the aircraft's name, seats and weights, so Enter keeps it. See [Packages, cargo and your weights](#packages-cargo-and-your-weights).
5. **Packages**, when there are packages to the destination that fit the aircraft: you are asked whether to load them, before the booking, because FS Airlines fills whatever room is left with its own cargo once the flight is booked.
6. **The booking.** For a charter you hear a summary and it is booked only when you say Yes.
7. **Plan it in SimBrief now?** Yes opens SimBrief with the booked passengers and cargo filled in, packages included.

**Aircraft that can fly there** answers "how do I get to this airport?". Put the destination in To and press it. It lists the airline's free aircraft that have the range to fly there from where they are parked, one line for each type at each airport, for example *"Boeing 737-800 at Dublin, EIDW: 1,250 nautical miles to EFRO. 3 free. 420 nautical miles from you."* The list is sorted from the airport in From: aircraft at that airport come first, then the airports nearest to it, and each line says how far, for example *"40 nautical miles from EGNX"*. With From on My airport or Any airport, it is sorted from where you are. **Fly from there** puts that airport in From and shows the scheduled flights from there to your destination, with **Book this flight**, **Book a charter instead** and, for airline managers, **Add it to the airline schedule**; the steps above follow, starting the aircraft choice on that type. It needs a navigation database.

SimBrief comes last on purpose. FS Airlines decides the passengers and cargo when the flight is booked, so a plan made before booking rarely has the right weights and has to be made again (see [Packages, cargo and your weights](#packages-cargo-and-your-weights)).

If you have already made a plan, it is still used, when your SimBrief username is set in Settings:

- When your latest plan was made in the last 12 hours and leaves from the airport you are at, its destination is put in To for you when the page first opens, and the Status box says so, for example *"RJTT is from your latest SimBrief plan: choose Any destination to see every flight."* Nothing you chose yourself is ever replaced.
- When your latest plan is for the two airports you chose, the aircraft list starts on the plan's type, and the plan made after booking keeps its route.
- A charter takes the plan's passengers and cargo as its limits when the plan was made in the last 12 hours, so the charter fits the plan; the charter's summary says the limits before you book.
- A new schedule route starts with the plan's times and route.

When a scheduled flight is booked from Find a flight and your account may edit the airline's schedule, FSA Companion also brings that flight up to date in the schedule, once your SimBrief plan for it is read (on the Flight tab, or with **Read SimBrief plan again**): if the schedule's route or departure and arrival times differ from your plan's, it replaces them with your plan's and you hear *"Updated BVI1234's route and times in the airline schedule from your SimBrief plan."* The times are your plan's scheduled off-block and on-block times in UTC. Only the route and times change: the flight number, days, aircraft and price stay as they are. It only ever updates a flight that is already in the schedule, and it happens in the background, on the website, without using the airline's API allowance. Pilots who cannot edit the schedule are not affected. Turn it off on the General tab of Settings.

**Flight suggestions** suggests up to eight scheduled flights from where you are, and then up to four from other airports, worth flying now, each with an aircraft to fly it with and the reasons. Each reason starts with a light line and then gives the facts, for example *"Lonely aircraft: N738LO is feeling lonely in Kastrup. It last flew 30 days ago, the longest of the aircraft parked here."* The kinds of suggestion, and when each appears:

- **Money maker**: the two flights from where you are that earn the airline most for each hour flown. The figure is the route's average in the airline's log when it has been flown at least twice, otherwise an estimate from the distance and what that aircraft type earns per mile.
- **Somewhere new**: an airport you have never landed at.
- **Lonely aircraft**: an aircraft parked here that has not flown for 7 days or more.
- **Homesick aircraft**: an aircraft at another airport, away for 3 days or more from its base (the airport it starts most of its flights from), on the scheduled flight back there. You would move there first.
- **Your favourite**: the type you flew in 4 or more of your last 10 flights.
- **Long-haul challenge**: the longest flight from here, if it is at least 6 hours and longer than any flight you have flown.
- **Landing challenge**: to the airport where the airline lands hardest, an average of 250 feet per minute or more over at least 5 landings.
- **Race challenge**: a route whose record, block to block, is held by someone else.
- **Landing practice**: after a landing of 400 feet per minute or more, the shortest flight from here for another go.
- **Keep your streak**: when you have flown two or more weeks in a row and not yet this week, the quickest flight from here.
- **Fly together**: another of the airline's pilots is flying right now somewhere you can fly to from here.
- **ATC online**: up to two flights from here to airports with ATC on VATSIM right now, for example *"ATC online: controllers are waiting at Heathrow (EGLL). On VATSIM now: tower, with Thames Director and London Control above at EGLL, and Kobenhavn Control from above here at EKCH."* A centre or approach controller working the airspace over an airport counts (see [VATSIM](#vatsim)). Turn it off in Settings (see below).
- **Dust off a type**: a type you have flown three times or more but not for two months, on the best flight from here with one of them free, for example *"Dust off a type: the A350-900 misses you. You have flown it 12 times, 64 hours, but not for 3 months."*
- **Real-world route**: the two busiest of the airline's flights from here that real airlines fly too (for all of them, see **Show** below), for example *"Flown 9 times on 30 November in the real world, mostly A320 family and 737. The A320neo here is one of the types that flies it."* The aircraft picked is one of a type that flies it, where there is one. No airline is ever named. The figures come from the OpenSky Network, whose volunteers' receivers see the flights: every day a job reads one day's departures from as many airports as OpenSky allows (about 130): every airport in the airline's schedule, departure or arrival, so each one's figures are at most a week old and an airport newly added to the schedule is read the next day, then up to 300 of the busiest airports real airlines fly to that the airline does not serve yet. FSA Companion downloads them at most twice a day, using none of the airline's FS Airlines allowance. Where OpenSky has few receivers (parts of Africa, the oceans, some islands) the counts are low or missing.

The ones from other airports come last, and each says you would move there first:

- **Homesick aircraft**, above.
- **Change of scenery**: the best flight for the time from two of the airline's busiest airports (the ones most flights in its log start from).

**Weather as a reason to fly.** Flight suggestions also looks at the weather at the airports you can fly to from where you are. In the normal list you may see one **Challenging weather** suggestion and one **Calm weather** suggestion, each with the actual weather, for example *"Challenging weather: at Dublin now, wind 240 at 22 knots gusting 35, about 14 knots across runway 28L."* The Show box has two more choices, Challenging weather and Calm weather, which list every such destination from your airport. Challenging means demanding but flyable: 20 knots of wind or more, gusts of 25 or more, 12 knots or more across the likely landing runway, cloud below 500 feet, or visibility under 2 kilometres. An airport whose weather is poor (the limits of the destination weather warning, where you might have to divert) is never suggested, and neither is one with no weather report. Calm means visibility of 5 kilometres or more, no cloud ceiling under 1,000 feet, wind of 8 knots or less and no gusts. Crosswinds are worked out only when the navigation database is installed. The weather comes from the public aviation weather service, not from FS Airlines, so it uses none of your FS Airlines allowance, and it is kept for 10 minutes. If the service cannot be reached, the list simply appears without weather suggestions. Pilots in training still see only training flights.

If you have no flights with the airline yet, Flight suggestions shows only the training flights, the ones described under [Training for new pilots](#training-for-new-pilots).

**Show** picks All suggestions (the list above) or **Real-world routes**: every one of the airline's flights from where you are that real airlines fly, busiest first, for example *"BVI1846 to Schiphol, about 1 hour 12 minutes. Flown 11 times on 30 November in the real world, mostly 737 and A320 family. Aircraft here: JA78AN, 737 MAX 8, one of the types that flies it."* Each comes with the airline's free aircraft at your airport of the closest type to what really flies it: the same type, then the same family (an A321 for an A320 route), then any that can fly it. Where none of the airline's aircraft at your airport can fly it, the line says so, and Fly this one offers to move one there. Pilots in training see their training flights first.

Only flights that operate today and are free to book are suggested, each with an aircraft at the departure airport that is free to book, that the route allows, that can fly that far, and that is in at least 60 percent condition. The aircraft in your simulator comes first when its type fits, then the one in best condition. The lengths are worked out from the distance, because the schedule's own times are often out of date. **How long** narrows the list: any length, up to 2 hours, 2 to 5 hours or over 5 hours. Pick a flight and press **Fly this one** (or Enter): if it leaves from another airport, FSA Companion offers to move you first and tells you the cost; then the aircraft list opens with the suggested aircraft chosen; once it is booked, you are asked whether to plan it in SimBrief now. **New suggestions** works them out again. The suggestions come from what FSA Companion already keeps (the schedule, the airline's log, your flights and the live flights) and the website's own list of the airline's aircraft, read with your sign-in at most every 10 minutes. None of it uses the airline's shared API allowance.

An aircraft below 95 percent condition says so in the aircraft lists, for example *"condition 93 percent, below 95 percent"*, and when you book it.

**More about the flight list.** The schedule's clock times are not shown: fly a booking whenever you like. Many of FS Airlines' scheduled times cannot be right (FS Airlines gives 8,000-mile flights a 50-minute slot), so where a flight's times are impossible for its distance, the flight time is estimated from the distance and says "about". When you book, you choose from the aircraft actually available. The aircraft list starts on the closest to the type wanted (your SimBrief plan's, the suggestion's, or the one in your simulator): the same type, then the same family. Its last choice, **Move another of the airline's aircraft here**, lists the airline's free aircraft elsewhere that can fly the flight, the closest types first and then the nearest; you hear the cost of moving it before anything is paid, and once it has arrived it is chosen in the list, ready to book. This is the same for every booking: this page and every Flight suggestions suggestion. Each aircraft in the list ends with an estimate of what the flight would earn, for example *"earns the airline about 1.3 million v$, your pay about 4,600 v$"* (see [Earnings estimates](#earnings-estimates)). **Estimate earnings** opens the estimate for the selected flight in a window to read line by line. **Move me to the departure airport** moves you there, after telling you the cost; it appears only when the selected flight leaves from somewhere else.

**Add a new flight to the schedule**, on Find a flight, is for airline managers who may add routes on the FS Airlines website: it is hidden once FSA Companion knows you may not, and until then pressing it tells you. It adds a flight before you plan it in SimBrief, so the order is: add it, book it, then press **Plan in SimBrief**. It asks for the departure airport (starting on the airport in From, or where you are) and then the destination (starting on the one in To, if there is one); type the ICAO codes. FSA Companion reads the schedule again first. If the airline already flies those two airports, you get the list of those flights with **Book this flight**, **Book a charter instead** and **Add it to the airline schedule**, so a flight is not added twice by mistake. Otherwise the Add to schedule window opens, filled in: the airline's next flight number, departure at the next whole hour in UTC, an arrival worked out from the distance, every day of the week, all aircraft, sim rate 16 and the standard ticket price. There is no route yet. Change what you like and press **Add to schedule**. With **Book it now** ticked (it is, to start with), the flight is booked straight away the usual way: an aircraft at the departure, your move if you are elsewhere, then the booking. Then you are asked whether to plan it in SimBrief now. When the plan is read for the booked flight (on the Flight tab, or with **Read SimBrief plan again**), FSA Companion copies the plan's route and times into the schedule, as it does for a flight booked from Find a flight. This happens only for flights added since FSA Companion was started.

#### Earnings estimates

FS Airlines does not say what a flight will earn until it is flown, nor how many seats sell at a fare. FSA Companion learns both from the airline's own flight log, which it keeps anyway for the standings, so an estimate uses none of the airline's API allowance. Tried on the airline's real log (2 December 2026), half the estimates were within 10 percent of what the flight then earned, and nearly nine in ten within 25 percent.

- The passengers pay the route's fare each: economy once, business twice and first four times, as FS Airlines counts. The aircraft's seats come from its own earlier flights (or its type's), and how full it will be from what the airline's flights have sold at fares like this one. Most flights fill up at an ordinary fare; well above it, fewer seats sell.
- Earlier flights between the same two airports, or nearby ones, correct the estimate: an airport that has always sent half-empty flights keeps doing so. The estimate says how many it went on, for example *"from 6 earlier flights on this route"*.
- The airline's income is the passengers and cargo less the costs, times the airline's multiplier (25 at BVI virtual), as FS Airlines works it out. Your pay comes from your own pay per hour on earlier flights and the flight's time.
- **Estimate earnings** lists each type of the airline's aircraft free at the departure that may fly the route, best earning first, with the seats and how full it should be; then what the money is made of; then the fare. When none is free there, it estimates with the aircraft last flown on the route.
- The fare line says what fare is typical on the airline for a route this long, and, once the airline has flown enough flights to tell, the fare that would earn the most: more passengers at a lower fare, or fewer paying more. Only airline managers can change a route's fare, on the FS Airlines website.
- Packages pay on top, and are not in the estimate.

There is no estimate without a navigation database (for the distance), a fare on the route, or an aircraft whose seats are known from earlier flights; the window says which.

**No aircraft at the departure**: when the airline has no aircraft free where your flight leaves, FSA Companion offers to move one there. It lists the airline's free aircraft that the route allows and that can fly the trip, nearest first. For the one you choose, it asks FS Airlines what the move costs and offers the ways the website offers at that moment (an instant transfer is not always on offer), for example *"Instant transfer: ZS-BVI is at FACT straight away, for 75,264 v$"* or *"Standard transfer: ZS-BVI arrives in 9.8 hours, for 18,816 v$"*. Then you are asked once more, with the price, and No is the default: *"Move ZS-BVI to FACT by an instant transfer? The airline pays 75,264 v$."* After an instant transfer you hear *"Moved ZS-BVI to Cape Town (FACT), for 75,264 v$."*, and the booking carries on with that aircraft chosen. A standard transfer's price question says the aircraft cannot be booked until it has arrived, so nothing can be flown with it before then; book once it has arrived. FSA Companion checks the aircraft really moved before saying so. The airline pays for the move. Not every rank may transfer aircraft; if yours may not, you hear why.

Before anything is paid for a scheduled flight, FSA Companion checks there is an aircraft free at the departure that the route allows. The order is always: your own move agreed (with its cost), then, if no aircraft is free there, an aircraft moved there (with its own price question), and only then your move and the booking, so nothing is paid for that is not used. When the flight only allows certain aircraft types and none of them is free there, you hear that, with the aircraft at the airport that cannot fly it: *"BVI0367 is only flown with the Boeing 737-800, and none is free at EGNX. The aircraft free there, McDonnell Douglas MD-11 or Airbus A320neo, cannot fly it."* A training flight with no training aircraft waiting says so and asks you to pick one with an aircraft waiting, or a manager to move one there, because pilots in training cannot move aircraft.

**A charter** is a flight of your own, between any two airports. In Find a flight, put the airports in From and To and press **Book a charter** (it is there whether or not the schedule has a flight). The steps are then: your move to the departure if you are not there; **aircraft**, the airline's aircraft you can charter there, starting on the type loaded in the simulator when there is one, and with none free the app offers to move an aircraft there (with the transfer choice and its price, as above); **limits**, where you can tick a passenger limit and a cargo limit, or press Enter for none; the SimBrief airframe; the summary; packages; and the offer to plan it in SimBrief. **Packages before booking:** when you book a scheduled flight or a charter and there are packages to the destination that fit the aircraft, the app asks whether to load them first, then books. FS Airlines fills whatever room is left with its own cargo when the flight is booked, so packages have to go on first; they pay several times more per kilogram. The load stays within the maximum zero fuel weight with a full cabin, and within your SimBrief plan's cargo when the plan is for the same aircraft type and route. Answer No and the flight is booked without them. In the limits step, the cargo limit covers the packages you load when booking as well: with a limit of 5,000 kilograms and 3,000 kilograms of packages loaded, FS Airlines' own cargo is limited to 2,000, and the app says so. If the charter is then not booked, the app tells you the packages are still on the aircraft. The cargo box starts on the most the chosen aircraft type can take, so when you tick the limit you start at the top and step down. You hear a summary, including the aircraft's registration and type, and the charter is booked only when you say Yes.

**Challenges** lists the airline's challenges and finds flights for them: see [Challenges](#challenges).

**My tours** lists the tours you have joined and not finished, the newest first, each with its next leg, for example *"Nordic Capitals, leg 3 of 8: Stockholm Arlanda (ESSA) to Oslo Gardermoen (ENGM), from your airport"*, or *"after a move to ESSA"* when the leg leaves from somewhere else. Press Enter on a tour, or **Fly the next leg**, and the steps are the same as Find a flight. **Open the Tours tab** goes to the Tours tab, where tours are found, joined and followed: see [Tours](#tours). With no tour joined, the Status box says so.

It starts on Find a flight. F5 refreshes it.

You can have one flight booked at a time, so while you have one, the booking choices are not shown. Booking buttons on the other tabs tell you to cancel it first.

#### Booked: getting ready

Once a flight is booked, the Flight tab shows:

- **Booked flight**: the route, the flight time, the aircraft and registration, the suggested departure stand (see [Stand suggestions](#stand-suggestions)), passengers, cargo and any packages on board.
- **Ready list**: what still needs doing before Fly!, one line each. It starts with your departure stand, then says whether you are at the departure airport, whether the booking's zero fuel weight is over the aircraft's maximum (see [Packages, cargo and your weights](#packages-cargo-and-your-weights)), whether the simulator's aircraft, fuel and weights match the booking, whether your SimBrief plan matches the booking (airports, aircraft type, passengers and cargo), whether your SimBrief plan lands over the maximum landing weight, and whether the FSAirlines client is open. The landing weight is checked against FS Airlines' own maximum for the type once its client has shown it on a flight in that type (FSA Companion remembers it), otherwise against the SimBrief airframe's. Its name tells you how many things there are to check. Below the checks is the brief, what the flight is: the load sheet (passengers, bags, cargo and packages, and the zero fuel weight to load the aircraft to, FS Airlines' own figures), the fuel (your SimBrief plan's against FS Airlines' estimate), and your SimBrief plan's off-blocks and on-blocks times with how long until off blocks. A brief line is left out when what it needs is not known.
- **Briefing**, from the FS Airlines website: estimated fuel, passengers by class, weights, and the destination's frequencies and runways. Its route is FS Airlines' own, so it is called **FS Airlines route** and does not change when you plan in SimBrief. If your SimBrief username is set, the line after it is your latest SimBrief route, for example *"SimBrief route: BAKUR UN546 STU"*, or *"direct"*, or a note that your latest plan is for other airports. It is read again each time the flight is refreshed and when you come back to the window, so a plan you have just made shows up.

The buttons are:

- **Say flight summary**: speaks the flight in one sentence, with the suggested departure stand;
- **Weather at both airports**;
- **Plan in SimBrief**: opens SimBrief with the booked flight filled in. If your latest SimBrief plan is for the same two airports, its route and departure time are filled in too (when that plan is for another date, more than 12 hours from now, the departure is set to 30 minutes from now instead; see [On time](#on-time)) (FS Airlines' own link has no route and uses the schedule's time). A plan that was only flown direct ("DCT") does not count as a route, so it is not copied forward, and the route is left for SimBrief to fill in. Passengers and cargo come from the booking, packages included (see [Packages, cargo and your weights](#packages-cargo-and-your-weights)). SimBrief keeps them only when the link names your own saved airframe, not just the aircraft type, so FSA Companion names the airframe you last planned that type with (it remembers one per type from every plan it reads). For a type you have never planned, it uses the airframe you added from the same maker when that maker publishes only one of that type, for example iniBuilds' A350-1000; otherwise SimBrief opens on its own default airframe for the type, and FSA Companion tells you the passengers and freight to enter. A freighter airframe you planned is remembered apart from the passenger one, and only used for a freight booking. An old plan's North Atlantic or Pacific track route is not copied to a plan for another date, because those tracks change every day. The detailed navlog is always switched on, because FSA Companion uses it for the expected landing time, the fuel checks and the position reports. The freight is sent in the weight unit you chose in Settings (with the account's unit chosen, the unit of your SimBrief plans), because the link's unit switches the whole plan to it.
- **Read SimBrief plan again**: reads your SimBrief plan now, for when you have just made a new plan or generated it again. The Briefing's SimBrief route and the Ready list are done again, and you hear what was read, for example *"SimBrief plan read: EGLL to LFPG, planned just now. It matches the booking."* When the plan does not fit the booking, it says so, and the Ready list has the details;
- **Suggest landing runway**: the runway ATC is landing aircraft on at your destination, when it is known: first SayIntentions' ATIS (while SayIntentions is running), then a VATSIM arrival ATIS. When ATC names more than one, or none is known, it takes the runway with the most headwind from the current weather; an ILS breaks a tie, and with a calm wind it picks the ILS or longest runway. It says where the runway came from, for example *"Runway 16R, the arrival runway on the SayIntentions ATIS."* The wind alone cannot choose between parallel runways, which is why ATC comes first. This needs a navigation database;
- **Load packages for this flight** (left out when the Packages tab, read at your departure in the last 15 minutes, shows no packages for your destination): the best paying packages that fit, priority ones first, never more than keeps the aircraft within its maximum zero fuel weight (see [Packages, cargo and your weights](#packages-cargo-and-your-weights)). You hear what it will load and why it stops there before anything is loaded;
- **Unload my packages**, shown only when the booked aircraft may have packages on board (the Booked flight list's "Packages on board" line). When that line says none, the button is not there;
- **Refresh**;
- **Cancel booking**: FS Airlines charges a fine. If you loaded packages onto the aircraft, you are offered the chance to unload them first. While a flight is under way the website cannot see the aircraft's packages, so in that case the offer comes straight after the booking is cancelled instead.

Once you press Fly! in the client, **Plan in SimBrief**, **Read SimBrief plan again**, **Load packages for this flight** and **Unload my packages** are hidden, since they belong before the flight, and the Booked flight and Briefing lists give way to the In flight list (see [Flying](#flying)). They come back if you abort the flight, when it ends, or if the client closes mid-flight.

When the FSAirlines client is open, its page appears below these: see [The client's page](#the-clients-page).

#### Flying

Once you press Fly!, the Flight tab answers one question: how is the flight going? It is laid out for that, from the top:

- **In flight**: a short list, one line each, in this order:
  - first, your arrival stand once it has been picked, before the top of descent, for example *"Arrival stand at EKCH: A 14, Gate Medium with jetway, free on VATSIM at 15:20 UTC."*;
  - the phase the client has recorded, such as Climb or Cruise;
  - your destination with its distance and bearing (or the airport you are diverting to);
  - the fuel on board;
  - until you land, the landing weight: the maximum, what the aircraft weighs now against it, and your SimBrief plan's landing weight, for example *"Landing weight: FS Airlines' maximum 66,000 kg; weight now 68,400 kg, 2,400 kg over the maximum: burn that before landing; SimBrief plan lands at 64,200 kg"*. The maximum is FS Airlines' own for the aircraft type, the one it judges an overweight landing by, once its client has shown it on a flight in that type; until then it is the SimBrief airframe's, and the line says so;
  - the sim rate, only when it is above 1, with the route's limit;
  - the penalties and events the client has recorded so far, numbered, or *"none so far"*;
  - the last three warnings FSA Companion gave you, newest first, with how long ago;
  - the booking: the flight and its two airports, the flight time, the aircraft and its registration, passengers and cargo, and the packages on board;
  - where FS Airlines' live map shows you, for example *"Live map: FS Airlines shows you over Russia, 50 nautical miles south-east of Irkutsk"*. The map updates every minute or two, so it can be a little behind;
  - the airline's other pilots in the air, nearest first, each with their distance and direction from your aircraft, for example *"Also flying: Robin Kipp, BVI3480, Boston to Hong Kong, 1,240 nautical miles north-east of you"*. After five, the rest are counted, and the [Live flights](#live-flights) tab has them all.

  Once you have landed, what the landing settled moves to the top: the policy check (see [The airline's policy](#the-airlines-policy)), your touchdown rate as FS Airlines recorded it (saying *"A hard landing"* above 600 feet per minute; if the flight must not be submitted, the next line says the client will be exited), then your stand and a reminder once End flight is available. Once you have parked with the parking brake set, the stand line says *"At stand A 14."*, naming whichever stand you actually stopped on, and adds the stand you were given if it was another one.

  Distance, fuel and sim rate come from the simulator, the rest from the client. Fuel and weights, here and everywhere else in FSA Companion, are in the unit your FS Airlines account uses, kilograms or pounds, the same as the client's own pages. The touchdown rate is read from the client's own log, the same figure the report uses. The line you are on is not rewritten while you read it; it updates when you move off it.

  If you restart FSA Companion during a flight, it reads the flight so far back from the client's log, so your touchdown rate, phase and penalties are still there. It does this only when the FS Airlines website shows your flight in progress.
- **ACARS messages**: the flight's company messages, newest first, then the selected message in a read-only text box, starting at its top. See [ACARS messages](#acars-messages).
- **Flight actions**: the client's buttons, with End flight, Divert! and High Speed Approved first and Exit last. A question the client asks appears first, with its buttons.
- **Status**: the flight in one line, for example *"Flying BVI3479, KBOS to CYHZ: Cruise. No penalties or events so far."* It also says when you are diverting and when End flight is available. Once you have landed, it starts with your touchdown rate as FS Airlines recorded it, for example *"Touchdown 497 feet per minute. BVI3479, KBOS to CYHZ: Landed. No penalties or events so far."* That stays until the report is uploaded, even if the client's window stops showing it after you set the parking brake. Then **Last flight** has it.
- The flight's buttons: **Show FS Airlines briefing** opens the briefing (fuel, weights, frequencies, runways) in a window of its own; Escape closes it. **Say flight summary**, **Weather at both airports** (the two reports open in a window while you are flying), **Suggest landing runway**, **Refresh** and **Cancel booking** are there as before.

The client's own Flying page is not shown: its speeds, altitudes and gear are what your aircraft already tells you. The ready list and your pilot details are hidden until the flight is over. If the client moves to another page during the flight, such as Divert or the report, that page appears in full, because you work it: see [The client's page](#the-clients-page).

#### Abandoning a flight

To stop a flight and put it back in the hangar, press **Exit** in Flight actions and answer **Yes** when the client asks *"Abort flight?"*. The client closes and you hear *"FS Airlines aborted the flight."*

FS Airlines still lists an aborted flight as in progress until the client is started again, so the Flight tab's Status says *"Aborted"* and offers a **Start the FS Airlines client** button (also **File, Start the FS Airlines client**). When the client opens it shows its aborted-flight page:

- **Delete Flight** ends the flight, so it goes back to the hangar at the departure airport, ready to fly again or cancel.
- **Continue Flight** carries on from where you stopped: load the scenario *FSA Autosave* in the simulator first, as the client's page says. This needs the client's autosave, which FSA Companion switches off by default (see [The FS Airlines client starts and hides by itself](#the-fs-airlines-client-starts-and-hides-by-itself)); with it off, Delete Flight is the way out.

A few seconds after either, FSA Companion reads your booking again.

**When the client gets stuck.** Sometimes the FS Airlines client stops tracking for a while (its own log goes quiet) while the simulator carries on, and catches up later. A minute after it stops, you hear *"The FS Airlines client has stopped tracking. Keep flying: it usually catches up by itself. Until then it will not see what the aircraft does, including the landing. FSA Companion is trying to wake it."*, and until it catches up the phase line in the In flight list adds *"but the FS Airlines client has not tracked since 17:06"*, so a frozen "Cruise" is not mistaken for where you are. A landing made while it is stuck is not measured by FS Airlines. When it catches up, you hear *"The FS Airlines client stopped tracking for about 23 minutes and has just caught up. FS Airlines may count the jump against the flight."* If the client then goes back to its start without uploading a report, the flight is no longer being tracked: you hear *"The FS Airlines client went back to its start without a report, so this flight is no longer being tracked."*, the Flight tab shows the flight as aborted, and FSA Companion reads your booking again. The cause is not known yet. As precautions, FSA Companion sets the client's autosave to None, tells Windows never to slow the client down while it runs in the background, and during a flight takes a picture of the client's window only when something has changed (a new page, a penalty, a new phase, something you pressed) instead of every second or so. Nothing you hear or see is lost by that: penalties, phases and the touchdown come from the client's own log, and the figures come from the simulator. If the client does go quiet for 15 seconds or more in flight, FSA Companion writes what the client and the network were doing at that moment to companion.log (lines marked *hang*), again every minute, and when it comes back. Those lines include where each of the client's threads is waiting, and a minute in FSA Companion saves a small snapshot of the client for a debugger in `%APPDATA%\FSACompanion\dumps` (the newest five are kept). If it happens to you, please send companion.log: those lines are how the cause will be found.

#### After the flight

When the client has uploaded the report, FSA Companion opens the **flight debrief** (see below), and the Flight tab shows **Last flight**: the report, with its rating, penalties, touchdown, fuel and pay, and where the flight puts you in the airline this week. Below it, **The trip back** offers the same choices as a SimBrief plan, for flying back where you came from: the scheduled flight back if the airline has one, a charter back, or adding the return to the schedule if you may. The booking choices are below that, as usual.

#### The client's page

This is the FSAirlines client's current page: its title, every line it shows, and your pilot details. Below them are the client's own buttons, boxes and dropdowns with proper names, each named after the line it sits on. Pressing one presses the client's. When the client moves to a new page while you are on its page, the cursor moves to the new page's lines.

- On **Confirm Flight**, the client's two Change buttons become *Offload passengers to fit maximum take-off weight* and *Offload cargo to fit maximum take-off weight*. They remove passengers or cargo at once. Only going Back and pressing Fly! again undoes that, so you are asked first.
- **Fly!** first checks your aircraft against the booking: the aircraft type, being at the departure airport, the fuel, the zero fuel weight and the maximum take-off weight. If something does not match, one box lists it. OK presses Fly! anyway, Cancel does not. When everything matches you hear nothing.
- The **Flying** page is shown as the In flight list and Flight actions instead: see [Flying](#flying).
- On the **divert** page, a list of the nearest airports appears, with their distance and longest runway (and, for the nearest six, their weather, marked POOR when it is below the limits under [Destination weather](#destination-weather)), and a button that types your choice into the client. This needs a navigation database.
- When the client asks a question, it appears at the top of the controls with its buttons.

FSA Companion also gives the client's own window proper labels, so its buttons and check boxes make sense if you use it directly.

#### The flight debrief

While you fly, FSA Companion records your aircraft's figures from the simulator once a second: position, height, speed, vertical speed, bank, heading, flaps, gear and g. FS Airlines' own black box is only a list of events, and its map track has no height or speed, so this recording is what the debrief is judged from. It is kept on disk, so restarting FSA Companion during a flight does not lose it. It costs nothing from FS Airlines: the money and fuel come from the report the app already reads for the competition.

When the report is uploaded, the debrief opens as a window with each section in its own list, under its own heading. Tab moves from section to section, and each says its name and how many lines it has; arrow through a section's lines. It opens on the Verdict.

- **Verdict**: a mark out of 100 and a word (Excellent, Good, Fair or Needs work), with what cost points, for example *"Good flight: 85 out of 100. Points off for unstable at 500 feet."*, and your FS Airlines rating.
- **Challenge complete**, when the flight completed a challenge (see [Challenges](#challenges)).
- **Your milestones**, when the flight added something to your own record: a new airport and how many that makes (*"A new airport for you: Lisbon (LPPT), your 143rd."*), a new country (*"Your first time in Portugal: your 23rd country."*), your first flight in a type, your first back in one after two months or more (*"Back in the A330-300 after 3 months."*), hours on a type (*"Milestone: 100 hours on the A330-300!"*), career milestones (flights, hours, distance and passengers carried with the airline) and the anniversary of your first flight with the airline (*"One year with the airline: your first flight was on 20 November 2025."*). It all comes from your whole FS Airlines record, so years of flying count. This section is always there when there is something to say, whatever the friendly competition setting; with the debrief turned off, it comes in its own window.
- **Landing**: the touchdown rate and how it felt (butter, smooth, good, firm, hard or very hard), the speed and whether the wings were level, which runway and how far past the threshold the wheels met it (in the touchdown zone, a little long or long), how far you were from the centreline, a bounce, and how much runway was left when you were down to taxi speed.
- **Approach**: your final approach speed, then the usual airline stable-approach checks at 1,000 and 500 feet above the runway: sinking no more than 1,000 feet per minute, gear down, landing flaps, wings within 10 degrees of level, and speed within 20 knots fast or 10 knots slow, for example *"At 500 feet: 750 feet per minute down, 140 knots, gear down, flaps 100 percent. Stable."* Then where you were against the glidepath and the centreline at 3 miles and at 1 mile, and the approach as a sentence, for example *"You descended at about 900 feet per minute from 3,000 feet, 9.5 miles out, to 1,800 feet; then flew level at 1,800 feet for 40 seconds, 5.2 miles out; then descended at about 750 feet per minute to touchdown."*
- **The flight**: how long the climb took and to what level, how long you cruised, where you started down and your average descent rate, and anything unusual: faster than 250 knots below 10,000 feet, steep bank, high or low g, sim rate above 1, or taxiing faster than 30 knots.
- **Penalties**: any the FS Airlines client gave.
- **Race the clock**: your block time against the record on this route in the airline's log, for any aircraft and for your type, for example *"Route record: 1 hour 56 minutes by Robin Kipp in an A350-900. You were 7 minutes behind."*
- **Money and fuel**: tickets, cargo, packages, fuel, crew and catering, your pay, bonus and landing fee, the profit and what it earned the airline, and the fuel you burned.
- **What the passengers said**: up to four made-up comments from the cabin, for fun, from the flight's own figures: the landing above all, then a bounce or where on the runway you touched down, how late or early you were on blocks, a bumpy ride or a steep bank, and a verdict. A butter landing gets *"Wait, have we landed? I'm still waiting for the bump."*; a very hard one *"What's this pilot smoking? I'm writing to the airline."* A cargo flight hears from the cargo instead, and a ferry flight from nobody. The same flight always gets the same comments.
- **Friendly competition**: the news described below.

**Landing conditions.** The Landing section also tells you the wind on the runway as your wheels touched: where it came from, how strong, how much of it was across the runway and from which side, and the headwind or tailwind, for example *"Wind at touchdown: 040 at 18 knots, a crosswind of 14 knots from the left and a headwind of 12 knots."* If the wind was clearly stronger in the last half minute, it says how strong it got. A good landing in a crosswind of 10 knots or more earns a line of praise, for example *"A great crosswind landing: 14 knots across, touched down at 180 feet per minute on the centreline."* Good means no more than 300 feet per minute, within 25 feet of the centreline, on the runway in the first 3,000 feet, and no bounce. If you went around before landing, the Approach section says how many times. FSA Companion also keeps your own landing record on this computer: your strongest crosswind landing, with the airport and date, and how many of your landings were at night, judged by the simulator's own date and time. A new strongest crosswind appears under Your milestones, and the totals are listed in My career on the Logbook tab. All of this comes from FSA Companion's own recording of the flight, so a flight recorded by an older version has no wind or night information and nothing is said about it. Low-visibility landings are not counted, because the app cannot tell reliably what the visibility in the simulator was.

**Share my flight** copies a short summary for a WhatsApp group, with emoji: the flight, aircraft, distance and time, landing rate, debrief mark, rating, passengers, what it earned and any record. Paste it wherever you like. **Show debrief** under Last flight opens the debrief again. If FSA Companion is not the window in front when the report arrives, the verdict is spoken and the window waits until you next bring FSA Companion up. The heights in the debrief are measured from where your aircraft touched down, so a wrong altimeter setting does not change them. Without the navigation database you still get the landing rate, the gates and the flight, but not the runway, glidepath or centreline.

Before you fly, your booked flight shows the route's record too, for example *"Route record: 1 hour 56 minutes by Robin Kipp in an A350-900."*

### Airline

The Airline tab shows the airline's big hitters, from every pilot's flights. Choose the **Period**: this week (from Monday, UTC), last week, or this month.

Time in the air for **your own** flights is FSA Companion's own block time, from off blocks to on blocks, not FS Airlines' figure. FS Airlines works its time out from the simulator's clock, which can jump during a long pause and add hours you never flew. FSA Companion's clock stops while the simulator is paused in the air. Only what FSA Companion shows changes: the FS Airlines website, and what other pilots see, still use FS Airlines' figure. Other pilots' flights are shown as FS Airlines gives them. This applies to flights filed with FSA Companion running from version 1.33.1.

- **Big hitters**: an award for each, naming the pilot: longest in the cockpit, biggest earner (the most earned for the airline), most flights, furthest flown, most passengers, top hauler, explorer (most airports), longest single flight, smoothest landing, most consistent landings (the best average over at least 3 landings), cleanest flying (the most flights rated 100), and everyone with a perfect record.
- **Your place**: where you stand, and how much more time in the air passes the next pilot and catches the leader. Then your week streak, and your records from your whole history with the airline: smoothest landing, longest flight, most passengers and best week.
- **The airline**: for this week, it starts with the weekly goal: how much more time in the air the airline needs to beat last week, or that it already has. Then the period's totals: flights, pilots, time in the air, distance, passengers, cargo, earned for the airline, paid to pilots, average rating and airports visited. "Earned for the airline" is the same flight revenue the airline's Finances page shows for each flight.
- **The bank**: for airline managers, what the airline's bank did over the period, from its Finances page: how much it gained or lost, money in and out, then each kind (flight revenue, aircraft sold, A-checks, seat changes and so on). Pilots who cannot open the airline's finances do not see this part.
- **Standings**: every pilot, by time in the air.
- **Latest flights**: the airline's most recent flights, with the pilot, route, time, rating, what the flight earned the airline and landing rate.
- **Pilots**: every pilot of the airline, those flying first, then those with a flight booked, then by when they were last active, for example *"Tyler Rodick, Trainee, booked BVI0124, Atlanta to Miami, A320 F-AQNZ, at Hartsfield - Jackson Atlanta I, last active Nov 30, 23:31"*. A pilot in the air shows the flight and where it is, from the Live flights list. It comes from the airline page on the FS Airlines website, never from the shared API allowance.
- **Read my messages**, a button below the lists, opens your crew-centre messages, newest first (see [Crew-centre messages](#crew-centre-messages)).
- **Wrapped**, beside it, opens your month or year in one window: see [Wrapped](#wrapped).
- **Challenges completed (running now)**: each challenge running now that someone in the airline has completed, with who and when, first first, for example *"Christmas Run (until 24 December): Gus Pacleb (3 December), Robin Kipp (9 December)."* The last line counts the challenges nobody has completed yet. See [Challenges](#challenges).

### The friendly competition

Everything above is worked out from the airline's flight reports, so every pilot sees the same results, and nothing is posted anywhere. FSA Companion also speaks it at the moments it matters:

- **After each flight**, once the report is uploaded: where the flight puts you this week (*"You moved up to 2nd this week, passing Gus. 1 hour 3 minutes behind Robin."*), whether it took the airline past last week's total, your week streak (*"That is 4 weeks in a row."*), personal bests (your smoothest landing, longest flight, most passengers or best week ever), and the airline's first flight into an airport in as long as its log reaches back. Your own firsts and milestones (a new airport, country or type, 100 flights, 500 hours and so on) are in the debrief's **Your milestones** section instead, so you hear them even with the competition news off. These come up as the **Friendly competition** section of the flight debrief (or, with the debrief turned off, in their own **Friendly competition** window), one line each, so you can read them at your own pace and none is lost to speech you talked over; press Enter or Escape to close it. If FSA Companion is not the window in front when the report arrives, the news is spoken and the window waits until you next bring FSA Companion up, so it never takes the keyboard away from the simulator. The same lines appear under **Last flight**, just after the policy check.
- **Your landing trend**: after each flight, and under your records on the Airline tab, how your landings are going, for example *"Your last ten landings average 150 feet per minute, smoother than the 250 of the ten before them."* The Airline tab also names the aircraft type you land best. It starts once you have five landings with a recorded rate.
- **When another pilot's flight comes in**: about a minute after their flight leaves the live map, their report is spoken, with an achievement for a landing worth hearing about, for example *"Robin Kipp's flight to Hong Kong is in: rating 100, landed at 45 feet per minute, earned the airline 10,360,850 v$. Achievement: the smoothest landing in the airline this week!"* A flight that ended somewhere other than its destination is reported as *"Robin Kipp's report for the flight to Hong Kong: …"*. The achievements, biggest first: the smoothest landing in the airline's log, the smoothest this week, the pilot's own smoothest on record, or a butter landing (60 feet per minute or less). FS Airlines records a landing rate of 0 when it did not catch the touchdown, so that is said as *"landing rate not recorded"* and never counts as a smooth landing.
- **When a pilot starts a flight** you hear it once. A flight that drops off the live map and comes back (a tracker that stalled) is the same flight and is not announced again.
- **The first time you start FSA Companion in a new week**: last week's winners and the airline's total to beat.
- **Every start**: who has passed you in this week's standings since you last looked, and your week streak while this week is still to fly.

The start-up news is spoken after the welcome, never shown as a window. The one window at start-up is your [Wrapped](#wrapped), once a month, after the news has been spoken.

Personal bests and firsts wait until you have a few flights on record, so a new pilot's every flight is not a record. Turn the speech and the window off on the General tab of Settings; the tabs show it all either way.

### Live flights

The Live flights tab shows who from the airline is flying right now and where they are. It comes from FS Airlines' public Flight Monitor and the airline's page on the FS Airlines website, so it uses none of the airline's shared allowance of requests (see [The window](#the-window)).

- **Status**: how many pilots are flying, how many flights are booked and waiting, and when the list was last updated, for example *"1 pilot flying for BVI virtual. Updated at 11:45 UTC. 1 flight booked, in the hangar."*
- **Live flights**: one line per flight: the pilot, flight number, route, aircraft, phase, where it is, and how far there is to go, for example *"Robin Kipp, BVI3480, Boston to Hong Kong, A350-900, cruise, over Russia, 50 nautical miles south-east of Irkutsk, 1,822 nautical miles to go"*. While you are in the sim, each line ends with how far the flight is from you, for example *"1,240 nautical miles north-east of you"*. Your own flight comes first, as "You". Its phase is the one your FS Airlines client is reporting right now; other flights' phases come from the website. If the website's phases are more than a few minutes old, they are left out rather than read out wrong.
- Where a flight is, is told from a major city a listener knows, with the state, country, sea or ocean it is over: *"over Kansas, United States, 80 nautical miles north-west of Wichita"*, *"over the North Atlantic Ocean, 712 nautical miles east of St. John's, Canada"*, *"over London, United Kingdom"*. A big city wins over a nearer small town. A flight still on the ground is at its airport: *"at Logan International (KBOS), Boston"*. The map of cities, countries and seas is built into FSA Companion (from Natural Earth, which is free to use), so it needs no internet beyond the flight list and no navigation database. The airport names need the navigation database.
- Press **Enter** on a flight (or the **Details** button) for its details: the route with both airport codes, aircraft with its type code, phase, position, heading, how far it has flown and has left as a percentage, and the scheduled departure and arrival in UTC, with how long until arrival. Escape closes the details.
- **Booked, in the hangar**: flights pilots have booked but not started yet, with who booked each one and the aircraft, for example *"BVI0124, Atlanta to Miami, scheduled 12:00 UTC, booked by Tyler Rodick, A320 F-AQNZ, in the hangar (not started yet)"*. Your own booking says *"booked by you"*. FSA Companion finds who booked from the airline page's pilot list, which marks each pilot "Flight booked", and from those pilots' profile pages, which show the booked flight; the registration is the airline's one booked aircraft of that type at the pilot's airport. When it cannot tell (two pilots booked the same type at the same airport, or the same charter route), it gives only the type, or names nobody rather than guess. A just-booked flight can take a minute to get its name. It is looked up only while the Live flights tab is shown, from the website, never from FS Airlines' shared API allowance. Once the flight starts it leaves this list and appears in Live flights.
- **Last 5 flights**: the airline's five most recent flights, with the pilot, route, aircraft, arrival time, rating and distance. This needs your FS Airlines sign-in.

The list updates every minute while the tab is open, and every two minutes otherwise (for the spoken notices and the In flight line). Press **Refresh** or F5 to update it now. The line you are on is not rewritten while you stay on it, so your screen reader does not read it again every minute; move off it or press Enter to hear the newest position.

### Packages

FS Airlines has paid cargo packages waiting at airports. The Packages tab lists every destination with packages waiting at your airport, with the distance, bearing, number of packages and their weight. Sort by most weight, most packages or nearest, and limit the distance. While you are flying it does not read them (FS Airlines still places you at your departure airport until the flight is filed, and packages are loaded before Fly!); F5 reads them anyway.

- **Show packages** (or Enter) lists each package's size, whether it is priority, and its pay.
- **Load packages onto an aircraft** fills an aircraft with the best paying packages that fit it, priority ones first, after you confirm. When not all of them fit, it picks the set that pays the most, not just the best paying first. For your booked aircraft it also keeps within the maximum zero fuel weight, as Load packages for this flight does.
- **Charter there** starts a charter to that destination: aircraft, limits, summary.

### Fleet

The Fleet tab lists the airline's aircraft by exact type, for example Airbus A350-900ULR, with where each is parked and its condition. If your account can download the airline's aircraft list from the website (managers can: it is the Export Aircraft CSV on the Fleets page), FSA Companion reads that instead, which costs none of the shared allowance, and each line also says when the aircraft last flew and, if it is not free to book, why (booked, mothballed, being sold or being transferred). Otherwise the list comes from FS Airlines as before. Filter by fleet, type, location and condition, or type in the Search box: a registration, a name, an aircraft type or an airport code such as EGLL shows only the aircraft that match. In any list box of choices in the app, such as Location here or From and To when booking, typing jumps to the matching choice: type lp to reach the first airport starting LP, or the whole code to land on it. Aircraft only move when a flight starts or ends, and FSA Companion watches the airline's flights on FS Airlines' public Flight Monitor, which costs none of the shared allowance. So when you open the tab after one of the airline's flights has started or ended, the list is read again. It is also read again straight away with F5 or Refresh, keeping your filters. If the Flight Monitor cannot be read, the list is read again after half an hour instead. The three buttons below that depend on where an aircraft is check its position with FS Airlines first whenever a flight has started or ended since the list was loaded, and tell you if it has moved. **Aircraft details** (or Enter) gives the type's weights, range and speeds, and that aircraft's cabin layout and condition.

- **Book a flight with this aircraft** opens Find a flight on the Flight tab with flights from that aircraft's airport, and when you book one, the aircraft list starts on that aircraft. FS Airlines only lets you book from the airport you are at, so if the aircraft is somewhere else you are first asked whether to move there, with the cost. Yes moves you and shows the flights you can now book. No still shows that airport's flights (with **Only flights I can book now** switched off), and you will need to move before booking one; **Move me to the departure airport** is right below the list.
- **Charter with this aircraft** asks for the destination and starts a charter with that aircraft selected.
- **Move me to this aircraft** moves you to where it is parked, after telling you the cost. It appears only when the aircraft is somewhere else.
- **Move this aircraft** moves the aircraft itself, by default to the airport you are at (type another ICAO code to send it elsewhere). You hear the instant and standard transfer costs and choose one, as described under [No aircraft at the departure](#no-flight-booked-booking).
- **Repair this aircraft** reads the website's repair quote for the aircraft: its condition, the work it needs and how many days it will be out of service, the cheapest maintenance centre at its airport against FS Airlines' own price, and the airline's balance. Nothing is paid until you answer Yes (No is the default). The button is only there for accounts that manage aircraft; if FS Airlines does not offer you the repair, you are told and the button goes.

- **Aircraft's story** (Alt+S) opens a small window with the aircraft's story, one sentence per line; arrow up and down to read it, and press Escape to close. It tells you what the aircraft is and where it stands, how many flights, hours and miles it has flown in the airline's logbook and what it earned, how many pilots have flown it, who flew it most and last, its smoothest and hardest recorded landings, and where it has been: how many airports, countries and continents, its furthest north, south, east and west, its longest flight, its favourite route, the airport it lands at most, and its last few flights. FS Airlines does not give a build or purchase date, so the story never claims an age: it says when the aircraft first appears in the logbook and how far back the logbook goes (about the last 2,000 airline flights). Airport names and the furthest points need the navigation database; without it you still get countries and continents. The story costs no FS Airlines calls.

### VATSIM

The VATSIM tab shows VATSIM's events and the airports busiest on VATSIM right now, from VATSIM's own public data. None of it uses the airline's shared allowance.

- **Events**: **Show** picks on now, the next 24 hours (the default), the next 7 days or all upcoming; **Airports** picks any airport or only airports in our schedule. Controller exams are left out. Each line gives the event, its airports, when it runs and the routes it names, for example *"Spilled Milk Run Monday: Gold Coast (YBCG) and Sydney (YSSY). On now until 1100 UTC. Routes: YBCG to YSSY, YSSY to YBCG."* **Event details** shows its description and its page on VATSIM's website.
- **Fly into this event** and **Fly out of this event** (Enter asks which): when the event has more than one airport, or names routes, you choose one.
- **Busiest airports on VATSIM now**: the airports with the most pilots waiting to leave and on their way in, for example *"Boston (KBOS): 59 departing, 59 arriving. ATC: ground and tower, with Boston Control above"*, or *"No ATC"* at the end when nobody covers it. **Fly into this airport** and **Fly out of this airport** work the same way (Enter asks which).
- **Airports with ATC online on VATSIM now**: every airport with a controller of its own (tower, ground, delivery, apron, departure or approach), the most positions first, with any approach or centre above it, for example *"Heathrow (EGLL): delivery, ground and tower, with London Control above, 64 pilots departing or arriving"*. Airports covered only by a centre are not listed one by one (a centre can cover hundreds), but they count everywhere else. **Fly into this ATC airport** (Alt+N) and **Fly out of this ATC airport** (Alt+U) work the same way (Enter asks which).

Who counts as covering an airport: its own controllers (delivery, apron, ground, tower, departure or approach), an approach controller whose area takes it in (for example SoCal Approach over Los Angeles), and a centre whose sector takes it in (for example London Control), the way VATSIM controllers cover the airports below them. FSA Companion works this out from VATSIM's own map data, the same outlines VATSIM's radar maps draw: about 5 MB, downloaded once a week and kept on your computer. If that data cannot be read, only the airports' own controllers are known, and FSA Companion says a centre may still be covering an airport rather than saying there is no ATC.

The VATSIM tab reads VATSIM in the background, so FSA Companion stays usable while it loads.

**Flying into** an airport, you choose where from: **Fly from where I am**, or **Fly from another airport**, where you type that airport's ICAO code. You choose the flight or charter first; only then are you asked to move there, with the cost. If you are already at the airport, only another airport is offered. **Flying out of** an airport you are not at, the move there is offered (with its cost) when you book. An event route has both ends already.

**For an event**, each scheduled flight also says when you would get there if you left within the hour (about 45 minutes to get going, then the flight time), against the event's hours: *"you would land about 19:45 UTC, during the event"*, *"about 2 hours before the event starts"* or *"after the event ends at 22:00 UTC"*. Flying out of an event, it says when you would leave. The flights that fit come first.

Then the usual steps. FSA Companion lists the airline's scheduled flights that fly it, the ones from your airport first and those operating today next. Below the list are **Book this flight**, **Book a charter instead** and, when you may add routes and both airports are known, **Add it to the airline schedule**. With no scheduled flight, the window says so and offers the other two. A scheduled flight goes through the move (with its cost), the aircraft list, the booking and SimBrief, as in Flight suggestions, including moving an aircraft there when none is free. A charter goes step by step too: the destination if the way you chose leaves it open, the offer to move an aircraft to the departure if none is free there, the move to the departure (with its cost), the aircraft you can charter there, the charter's summary to confirm, and SimBrief. Nothing is paid until a destination and an aircraft are certain. A new schedule route opens the usual Add to schedule window with the two airports and times worked out from the distance. If you are still in training, FSA Companion points you to your training flights first. F5 reads VATSIM again.

### Logbook

The Logbook tab shows your career (rank, rating, flights, hours, average rating, and the distance, passengers, cargo and packages you have carried), then your recent flights. Press Enter on a flight to open its report, with its rating, penalties, touchdown, fuel and pay.

Below them, three buttons open your whole FS Airlines record, one line at a time:

- **Passport** (Alt+P): how many airports and countries you have flown to, then each country in the order you first went there, with the date and its airports, for example *"Portugal: first visit 3 March 2024, 2 airports: Lisbon (LPPT), Faro (LPFR)."* Countries are counted the way the country challenges count them.
- **Airports visited** (Alt+V): every airport you have flown to or from, in the order you first went there, with how many of your flights used it.
- **Aircraft types** (Alt+T): your hours and flights on each type, most hours first, and when you last flew it.

## Stand suggestions

FSA Companion suggests a stand your booked aircraft fits, at the departure airport and at your destination, and checks that nobody on VATSIM is using it. It needs the navigation database (see [The navigation database](#the-navigation-database)). It makes no FS Airlines requests, so it uses none of the airline's shared allowance.

**How the stand is picked.** The stand must be big enough for the aircraft's wingspan. The span comes from the booked aircraft type, or from the simulator once you have loaded that type. For passengers, a gate with a jetway comes first, then any gate, then a ramp. For a cargo flight, a cargo ramp comes first. Stands kept for named airlines come after open ones. Among the rest it picks the tightest fit, so an A320 is not put on a stand for a 777. The stands are named exactly as MSFS Blind Assist's taxi and gate lists name them, so you can find the stand there.

**How VATSIM is checked.** VATSIM publishes every connected pilot's position. A stand counts as taken when an aircraft is stopped within 25 metres of it, or when the wings of an aircraft parked next to it would overhang it. The 25 metres allows for other pilots' simulators and scenery putting a parked aircraft a little off where yours draws the stand. At UK airports, FSA Companion also reads VATSIM UK's stand system, which knows which stands are occupied, assigned to other pilots or blocked by a neighbour. Everything leans towards calling a stand taken. If VATSIM cannot be reached, the stand is never called free: you are told VATSIM could not be checked.

**Departure.** The stand is a line in **Booked flight**, there before you load in or press Fly!, for example *"Departure stand: L 407, Gate Medium with jetway, free on VATSIM."* It is checked against VATSIM again every two minutes until the flight starts, whether the window is open or FSA Companion is in the tray, and whenever the booking is refreshed. The same stand stays unless someone takes it. Then you hear the new one, for example *"Your departure stand L 407 at EIDW is now occupied by EIN123. New departure stand: L 409, Gate Medium with jetway, free on VATSIM."* Once you have loaded in parked on a stand at the departure airport, there is nothing to suggest, and the line says *"Departure stand: you are parked at L 407 at EIDW."*

**Arrival.** Before the top of descent (200 nautical miles from your destination, or from the airport you are diverting to, or earlier when your SimBrief plan's top of descent is further out), FSA Companion picks a stand and sends it as an [ACARS message](#acars-messages): you hear the chime and *"ACARS: arrival stand allocation."*, and the message says, for example, *"Arrival stand at Kastrup, EKCH: A 14, Gate Medium with jetway, free on VATSIM."* It checks again as you descend through 10,000 feet, and once more a few seconds after you leave the runway after landing, so a stand taken during the approach is caught before you taxi in (this needs a navigation database to know where the runways are; without one it checks once you have slowed below 25 knots). If the stand has been taken at either check, an **Arrival stand changed** message says *"Your arrival stand A 14 is now occupied by SAS213. New arrival stand: …"*. If it is still free, nothing comes. If you are connected to VATSIM at a UK destination and VATSIM UK has assigned your callsign a stand, that is your stand, and the message says, for example, *"VATSIM UK has assigned you stand 509 at Heathrow, EGLL. Gate Heavy."* The stand leads the **In flight** list. Once you park with the parking brake set, the line changes to *"At stand A 14."*

**With SayIntentions.** When SayIntentions is running (it keeps its flight file up to date) and its flight goes to the same destination, the arrival stand is the one SayIntentions assigns, and VATSIM is not asked. Until SayIntentions assigns one there is no stand line and no message. When it assigns a stand (or changes it), a message says so, for example *"SayIntentions has assigned you J 1 at Frankfurt, EDDF. Gate Medium with jetway."* If SayIntentions renames the same stand, or its file cannot be read for a moment, nothing is sent again. The stand is found by its name first, and if this scenery names it differently, by the position SayIntentions gives for it, in which case you also hear what SayIntentions calls it.

Both can be turned off on the General tab of Settings.

## On time

If your SimBrief username is set, FSA Companion keeps your flight against your SimBrief plan's times: off blocks, take-off, landing and on blocks. It uses SimBrief's own estimated times from the departure time you planned, not the airline schedule's times, which are often wrong. The plan is read when you press Fly! in the client, and again every few minutes until you are airborne, so a plan you make after Fly! still counts. It must be for the same two airports as the booking.

It must also be for when you are flying: its departure within 12 hours of now, on the date you chose in SimBrief. Beyond that, FSA Companion cannot tell which day you meant (a 07:00 departure seen at 20:00 could be 13 hours late, or 11 hours early for the next morning), so it does not time the flight against that plan. The Ready list says so instead, for example *"Your SimBrief plan departs 07:00 UTC on 1 December, 13 hours ago. For timings, generate a new SimBrief plan for when you are flying. Your FS Airlines booking is not affected."*, and so does Your timings once you have pressed Fly!. Press **Plan in SimBrief**: it keeps the old plan's route but sets the departure to 30 minutes from now, today, rather than copying the old time. FSA Companion finds the new plan within 3 minutes, until you are airborne.

Times are measured by the simulator's clock once the flight starts, so a raised sim rate does not make you early and a pause does not make you late. While the aircraft is airborne and not moving (the simulator paused), the flight's clock stands still, even when the simulator's own clock keeps running through the pause. Early or late is still judged against your SimBrief plan, by this clock. When a pause in the air lasted 5 minutes or more, the arrival report and the debrief say so, for example *"On blocks 10 minutes late, not counting 2 hours 5 minutes paused."* The times in the reports are then the flight's own, without the pause, so they read earlier than your computer's clock. If you do not pause, the times match the real clock and the schedule checks work exactly as before. A pause on the ground is not spotted this way, because standing still on the ground is normal; it is not counted only when the simulator's own clock stops, as it usually does. All times are UTC.

When each time counts: off blocks is when the client switches to Taxi, the moment the aircraft moves off its stand; airborne is its Take-off; landed is its touchdown. On blocks is when the aircraft last came to a stop with the parking brake set before you pressed End flight. The client's own "On Block" happens when End flight is pressed, often minutes after parking, so it is not used for the time.

The times are no longer read out: each one arrives as an [ACARS](#acars-messages) report, and you hear only its type, such as *"ACARS: off blocks report."*

- The **off blocks report** says, for example, *"Off blocks 16:52, planned 16:40: 12 minutes late."* Within 2 minutes counts as right on time.
- The **schedule report**, on reaching cruise, for example *"Schedule: airborne 13 minutes late. Expected on blocks 19:19 UTC, about 25 minutes behind schedule."* FSA Companion judges cruise itself from the simulator, not from the FS Airlines client, which often calls an early level-off "Cruise": cruise is when you have been level (within 300 feet) for a minute within 1,000 feet of your SimBrief plan's cruise altitude, or above it. If ATC holds you lower, or there is no plan, it is when you have been level for 8 minutes above 10,000 feet (above 3,000 feet on a flight that never climbs that high). Likewise the descent is when you are 3,000 feet below your cruise level and still going down, whatever the client says.
- In cruise, about once a minute, FSA Companion works out when you will land. With a SimBrief plan for the flight, it uses the plan's own time for the rest of the route: from the navlog, the planned time at the point you have reached, or without a navlog, the plan's flight time shared over the distance left. After 30 minutes in the air it corrects that by how your flight is keeping pace with the plan, so stronger or weaker winds than forecast move the estimate. Without a plan it uses the distance to go and your ground speed averaged over the last 10 minutes, so a gust does not swing the estimate. When that moves another 15 minutes behind or ahead of the plan, a **schedule update** says *"You are about 30 minutes behind schedule. Expected on blocks 19:34 UTC."* (or "ahead"). Back within 10 minutes of the plan it says *"Back on schedule."* It waits for two checks in a row, comes at most once every 30 minutes (real minutes, whatever the simulation rate), and stays quiet in the climb or the descent, below 100 knots, within 30 miles of the destination, on a diversion, or while the simulator is paused. A change that comes inside the 30 minutes is said once they have passed, if it still holds. Settings can make it at most once an hour, or turn schedule updates off.
- The **arrival report**, once you have parked, has the verdict, for example *"On blocks 4 minutes late. That still counts as on time, within 15 minutes. You made up 8 minutes after a late start."* Arriving within 15 minutes of the plan counts as on time, the airline industry's usual measure.

The Flight tab has a **Your timings** list, below In flight once you have pressed Fly!: off blocks, airborne, landed and on blocks, each with the planned time and the actual one, or, once you are airborne, the expected one, for example *"Landed: planned 18:46, expected 18:58, 12 minutes late"*, then your taxi, flight and block times against the plan. After your report is uploaded it shows that flight's times until your next flight starts. Your own line in the Live flights list also ends with where you stand, for example *"12 minutes behind schedule"*, *"on schedule"* or *"on blocks 3 minutes early, on time"*, and so does the status hotkey's sentence. There is no FS Airlines penalty for being late or early: this is for your own interest. The In flight list has a **Schedule** line with where you stand now, and the flight debrief has an **On time** section with each time against the plan, your taxi, flight and block times, and the verdict. An on-time arrival goes into Share my flight. FSA Companion also keeps your own on-time record on this computer (FS Airlines knows nothing of your SimBrief plan): the debrief adds how you are doing, for example *"That is 3 on-time arrivals in a row, and 8 of your last 10."*, and My career on the Logbook tab lists your on-time share over your last 10 arrivals, your average arrival, your streak and the flight closest to its plan. If you gave a delay reason in ACARS, the debrief's On time section says it, and it is kept with the flight in your record.

## Packages, cargo and your weights

FS Airlines works out your zero fuel weight as the aircraft's empty weight (DOW) plus the passengers at 77 kilograms each, their bags at 25 kilograms each, the cargo, the packages and the cabin crew. The briefing lists each of these, with the total as ZFW. For example, a Boeing 737-800 from Heathrow to Lanzarote: 41,413 empty, 11,704 for 152 passengers, 3,800 of bags, 75 of cargo, 5,400 of packages and 340 for the cabin crew, 62,732 kilograms in all. The booking's cargo figure (5,475 kilograms there) already includes the packages, and so does FS Airlines' SimBrief link.

**Your SimBrief airframe is the limit.** FS Airlines has one generic aircraft for each type, whatever add-on you fly, and its weights are often not your add-on's. Its Airbus A320 has a maximum zero fuel weight of 62,500 kilograms and weighs 41,244 kilograms empty; the Fenix A320 in SimBrief has 61,000 and 43,862, so it carries about 4,100 kilograms less. When you book, the **SimBrief airframe** step asks which airframe you fly, from every airframe SimBrief lists for the type (your own airframe from your last plan with the type comes first when it is not in SimBrief's list). FSA Companion then keeps the load within that airframe:

- **Packages** are loaded only as far as the airframe can carry them beside a full cabin.
- **A charter** gets a cargo limit from the airframe, so the booking is one the aircraft can be loaded to. The booking summary says so. A lower limit of your own is kept.
- **A scheduled flight** takes FS Airlines' own load, which nobody can limit. With the booking you are told when FS Airlines can load more than your airframe carries, and about how much. When its freight does not fit the airframe, Plan in SimBrief leaves the excess off the plan and tells you how much, so SimBrief's weights and fuel are for the aircraft as you can load it. Load the aircraft to the plan.
- **At Fly!**, the simulator's zero fuel weight is checked against your SimBrief plan for the booking, because the plan is what you load to. Loaded to the plan, nothing is said, even when FS Airlines' own figure is higher. With no plan for the booking, and FS Airlines' figure above your airframe's maximum, the maximum is the target.
- A charter also gets a passenger limit when the passengers alone would pass the airframe's maximum, and the cabin crew FS Airlines adds are counted in the cargo.
- A plan with fewer passengers than booked is not a mismatch when the plan is at its airframe's seats (FS Airlines' A320neo seats 195, an add-on's airframe may seat 174).
- The Ready list and the Packages tab check the booking against the same airframe.
- **Maximum landing weight** is always on the Ready list before Fly!, for example *"Landing weight: FS Airlines' maximum 66,000 kg; SimBrief plan lands at 61,200 kg"*, and on the In flight list until you land. FS Airlines' maximum comes from its aircraft page until its client has shown its own on a flight in that type.

The choice is asked at each booking, because one type can be flown with different add-ons; it starts on your last choice for that aircraft. SimBrief's own default airframe is in the list too, but SimBrief does not keep the booked load with it.

The order you do things in matters:

- **Book first, then press Plan in SimBrief** (the best way). SimBrief opens with the booking's passengers and cargo filled in, packages included. Load packages before you press it; if you load more afterwards, plan again.
- **SimBrief first, then book.** Find a flight fills in your plan's destination, but FS Airlines then decides the passengers and cargo itself, so they rarely match your plan. Answer Yes to "Plan it in SimBrief now?" after booking to make a plan with the booked load; your route is kept.

The Ready list on the Flight tab checks your latest SimBrief plan against the booking: passengers within 5, and freight within 500 kilograms of the booking's cargo. SimBrief counts the passengers' bags in its own "cargo"; FSA Companion compares only the freight, as FS Airlines does. So a plan whose flight plan shows, say, Baggage 19,511 lbs can still have no freight; the Ready list says so, and says what to enter in SimBrief, for example *"The SimBrief plan has no freight: its 19,511 pounds of baggage is the passengers' bags. The booking has 65,887 pounds of freight, packages included. In SimBrief, enter 65,887 pounds in Freight."*

FS Airlines' free payload for packages knows nothing of an aircraft's maximum zero fuel weight (MZFW), so loading packages up to it could leave a booking the simulator aircraft cannot be loaded to. **Load packages for this flight** therefore takes the MZFW from your SimBrief plan when it is for the booked type, otherwise from SimBrief's own figures for the type, and loads no more than keeps the briefing's zero fuel weight 50 kilograms under it. Its question says which limit applied and how many packages do not fit; those stay behind. Yes loads only the packages that fit, and No loads nothing and says "No packages loaded". No is the default button, so press Y, or move to Yes, to load them. If the booking is already at or over the MZFW, nothing is loaded and you hear by how much. The Ready list also says when the booking's zero fuel weight is over the MZFW, and how much of that is your packages. It suggests Unload my packages only when unloading would bring the booking within the maximum; otherwise the rest is FS Airlines' own load, which you cannot change, and you load the aircraft to its maximum instead. This happens when FS Airlines' own limit for a type is higher than your SimBrief airframe's: its Boeing 757-200 allows 188,000 pounds, while a SimBrief 757 airframe may allow only 184,000. If your simulator aircraft really takes the higher figure, set it on your SimBrief airframe. The Ready list then leaves out the "that is fine" note below. SimBrief's list of types is downloaded once a week; when SimBrief cannot be reached, the copy already kept is used, and with neither, only FS Airlines' free payload limits the load.

FS Airlines often fills an aircraft right up to its maximum zero fuel weight. SimBrief's empty weight for your aircraft is usually a little different from FS Airlines' (a PMDG 737-800 is about 800 kilograms heavier in SimBrief), so SimBrief cannot fit the whole load and trims the cargo, with the remark "PAYLOAD/CARGO LIMITED BY MZFW". That is nobody's mistake, and the Ready list says so. Fly the plan, and load the aircraft to the briefing's zero fuel weight.

SimBrief's passenger and empty weights are not FS Airlines', so even a matching plan's zero fuel weight differs a little. What matters is the aircraft in the simulator: the Ready list says when its zero fuel weight is more than 1,500 kilograms (or 5 percent) from the briefing's. Load the aircraft to the briefing's ZFW in its own loading tool, not to SimBrief's. An add-on aircraft often weighs more or less empty than the DOW FS Airlines counts for its type, and then even the booked load gives a different ZFW: the Ready list then says how much of the difference is the aircraft itself, whether your load matches the booking, and the payload that gives FS Airlines' figure.

## Challenges

The airline has challenges: things to fly for fun, alone or against the rest of the airline. Some come with the seasons, every year: a **Christmas Run** to Lapland in December, **Aurora Hunter** in the northern lights season, a **Ski Shuttle** to the mountains in winter, **Cherry Blossom Season** in spring, **Greek Summer**, **Oktoberfest**, **The Count's Castle** in Transylvania at Halloween, and many more. Some renew every week or month: **Busy Week**, **Passport Stamps** (three countries in a week), **Butter Month**, **Red-Eye**, **Spotless Ten**. Others can be done any time and stay done, counting flights from 1 December 2026, when challenges began, so they are a goal for everyone however long you have flown: **Queen of the Skies** (fly a 747), **The Speedbird Route** (Heathrow to New York), **Tricky Approaches**, **High Places**, **The Nordic Five**, **European Capitals**, **Around the World**, **Feather** (a landing under 50 feet per minute) and **Century** (100 flights).

**Finding them.** On the Flight tab, choose **Challenges** in **How do you want to book**. **Show** picks:

- **Still to do**: the challenges running now that you have not completed (the standard);
- **Completed by you**: those running now that you have;
- **Coming up**: seasonal ones starting in the next 60 days, soonest first;
- **All running now**.

Each line gives the title, how hard it is (easy, medium, hard or epic), how long it runs (*"until 24 December, 5 days left"*, *"this week, until Sunday"*, *"any time"*), the task, and your progress, for example *"2 of 3."* Under the list, **Challenge** has the selected one in full: its story, the task, your progress (which places you have visited and which are left, the countries or continents, the hours flown), and who in the airline has completed it and when.

**Flying one, step by step.** Press Enter on a challenge, or **Fly this challenge** (Alt+L). It asks where you want to fly from, where you are or an airport you type, then where to: for a route challenge (Project Sunrise, Coast to Coast) its routes, those from where you are first; for a list of places, the ones you still need, each saying whether the airline has a scheduled flight there from your departure (*"Rhodes: 1 scheduled flight"*, *"Chania: no scheduled flight, a charter or a new schedule route"*); for a country or continent challenge, an airport you type, checked that it counts. Then the scheduled flights, or, when there is none, **Book a charter instead** or, if your rank may, **Add it to the airline schedule**. Wherever you leave from, you are offered the move there, and if the airline has no aircraft free there, an aircraft moved there first, each with its cost said before anything is paid; then the aircraft, the booking and SimBrief. For a challenge that needs a type, the aircraft list starts on one that counts. Your flights are read afresh first, so a place you have just flown to is never offered again, and the list reads them again when you come back from a flight.

**Looking first.** **Find flights for this challenge** (Alt+I) lists flights in the schedule that count, without booking: from where you are first, then with one connection from there (*"BVI1: Kastrup to Helsinki, then BVI2 on to Rovaniemi."*), then from other airports, nearest first. For a challenge with several places it also gives a suggested order, for example *"Suggested order: Kastrup to Oslo (BVI12), then Oslo to Stockholm (BVI34), then Stockholm to Helsinki (no scheduled flight: a charter)."* **Flights for this challenge** lists flights in the airline's schedule that count towards it: from where you are first, then with one connection from there (*"BVI1: Kastrup to Helsinki, then BVI2 on to Rovaniemi."*), then from other airports, nearest first, where you are offered the move to the departure first. For a challenge about different places, places you have already visited for it are left out. Press Enter or **Book this flight** (Alt+T) on one: the booking goes just as from Flight suggestions, with the aircraft choice, an aircraft moved there if need be, and SimBrief. When no scheduled flight goes there, **Charter to it** (Alt+O) opens a charter to the nearest place still to visit. Challenges about how you fly (a soft landing, a clean flight, a night departure) count with any flight.

**How it is counted.** Everything comes from the airline's flight reports, the same ones the friendly competition reads, so nothing is posted anywhere and no extra requests are made: a flight counts when its report is in. When your report completes a challenge, just from flying normally or on purpose, you are always told, whatever the friendly competition setting: the debrief starts with *"Challenge complete: Christmas Run."*, or, with the debrief off, a window says so (or it is spoken when FSA Companion is not in front). When another pilot completes one, you hear it with their report, for example *"Gus Pacleb has completed the Christmas Run challenge."*; during a flight it comes as an ACARS company message. New challenges are not announced: look in the list when you like. Seasonal challenges count flights within their dates, weekly ones Monday to Sunday, monthly ones the calendar month (UTC), and the any-time ones every flight from 1 December 2026 (one added later counts from the day it was added). Others in the airline are counted from the airline's logbook, its last 2,000 flights.

**Every airport** a challenge sends you to has a proper ILS (a CAT I, II or III ILS with a glide slope, never a localizer alone or an offset IGS), so each one can be flown by ear. A few have short runways, under 6,000 feet, such as London City and Vagar: the challenge says so, and so does each flight there, because only small aircraft such as the 737-600, A318, A319, A220 or E-jets fit.

**The great long hauls** are each a single nonstop flight: **Project Sunrise** (Sydney to London or New York), **The Longest Flight in the World** (Singapore to New York), **The Kangaroo Route** (Perth to London), **Kia Ora, New York** (Auckland to New York), **Desert to Down Under** (Doha or Dubai to Auckland), **Texas to Melbourne**, **Over the Pole** (Hong Kong to New York), **Africa to America** (Johannesburg to Atlanta), **Barbados by Concorde** (Heathrow to Barbados) and **Seventeen Hours** (any flight that long).

**New challenges** need no new version of FSA Companion: the list is kept on FSA Companion's GitHub page, and the app reads the latest copy at most twice a day.

## Rosters

A roster is a day of flights, one after another, each leaving from where the last one landed. FS Airlines lets you book only one flight at a time, so FSA Companion keeps the roster on your computer and, each time a report is filed, offers to book the next flight for you. Rosters come after training: a pilot still in training flies the training flights first.

### Making a roster

On the Flight tab, choose **Roster** in **How do you want to book**, then press **Create roster** (it says **Create a new roster** when you already have one). The **Create roster** window asks **How do you want to make your roster**:

- **Build it for me from the airline's schedule**. Then fill in:
  - **How many flights today**: 1 to 8.
  - **Time you have today, in hours**: 1 to 18, in half hours. This is the whole day: the flights and a 45-minute turnaround between each one. The roster never goes over it.
  - **Aircraft**: any free airliner where you are, or one particular aircraft, here or at another airport. Light aircraft (the general aviation fleet, and types such as a Cessna 172 or Mooney wherever they are) are never used for a roster. With one at another airport the roster starts there, and booking the first flight offers you a move there first (you hear the cost).
  - **End the day back where it starts**: ticked by the standard.
  - **Also use real-world routes the airline does not fly yet**: only for pilots who may add routes to the airline's schedule. See below.

  Press **Create roster**. The roster window lists each flight, with the time it might leave and land if you start in about half an hour. Press **Accept, book the first flight**, **Show another roster** (never the same one twice), **Change what I asked**, or **Cancel**. Accept saves the roster and takes you straight into booking the first flight, the same steps as booking any flight: a move if you are somewhere else, the aircraft list (starting on the roster's aircraft), and SimBrief.

  A built roster uses one aircraft all day. It only uses flights that aircraft may fly (its type allowed on the route and within its range), never a training flight, never a flight another pilot has booked, and never the same route twice. Its first flight is always one FS Airlines lets you book from where you are; the flights after it can be any in the schedule. Every airport on it suits the aircraft: its longest runway is long enough, hard, and wide enough for an A380 or 747-8, so you are never sent to London City in an A321 or to a regional airport in an A380. It prefers flights the schedule runs today, flights of similar length, somewhere new at each stop, and, with any aircraft, an airliner sized for the day (a 737 for two-hour hops rather than a 747). A business jet flies a roster only when you choose it. If the number of flights you asked for does not fit the time, you are told and given fewer, with the reason: the shortest flight onward and how long that would make the day, or that no flight goes on from where the roster ends. If no roster can end back where it started, you are told and given one that ends elsewhere.

- **I'll pick the flights myself, one after another**. Press **Start picking flights**. A list shows the airline's flights from where you are. Choose one and press **Add, then pick the next**: it goes on your roster, and the list then shows flights from where that one lands, so the day follows on. The last line of the list, **Flights from another airport**, asks for an airport's ICAO code instead. Press **Done** when you have them all; you are asked whether to book the first one now.

You can also add a flight while browsing the schedule (**Find a flight** in **How do you want to book**): choose it in the **Flights** list and press **Add selected flight to roster**. If it does not leave from where your roster ends, you are asked first. The **From** box then moves to where it lands, so the list carries on from there.

### Your roster

When you have a roster, **Your roster** shows on the Flight tab, booked or not. The first line says which flight is next and how many are flown, for example *"Flight 2 of 4 next: BVI1624, Kennedy Intl (KJFK) to Ft Lauderdale-Hollywood Intl (KFLL). 1 flown."* Then a summary, then each flight; flown ones say *"Flown."*

- **Delete** on a flight in the list takes it off the roster. A flight already flown stays. Taking a flight out of the middle leaves a gap; you are told, and booking the flight after it offers you a move. If the flight you take off is already booked, it stays booked with FS Airlines.
- **Book next roster flight** books the next one.
- **Add flights to roster** opens the same list as picking the flights yourself, starting from where your roster ends.
- **Clear roster** asks first, then removes the whole roster. A flight you have already booked stays booked.

### After each flight

When your report is filed, the roster moves on and a window **Roster: flight 2 of 4** shows the rest of the day with three buttons: **Book the next flight** (straight into booking it), **Cancel the rest of my roster**, and **Later** (it waits for **Book next roster flight**). The window appears only when FSA Companion is in front, never over the simulator; until then you hear what the next flight is.

- If you diverted, the flight still counts, and the window **Roster: diverted** offers the flight on to where you were going: **Fly on to** (it becomes your next roster flight and is booked straight away), **Skip it** (the roster carries on from its next flight; when that leaves from somewhere else, booking it offers a move), **Later** (you are asked again when you press **Book next roster flight**), or **Cancel the rest of my roster**. The flight on is the airline's scheduled flight between the two airports when there is one free to book, otherwise a charter in your roster's aircraft. A diversion on the last flight of the roster keeps it open until you answer. Nothing is offered when the next roster flight leaves from where you landed anyway.
- A flight that is not on your roster does not move it on; you hear that the next roster flight is still the same one.
- A report filed while FSA Companion was closed is caught up from your flight history the next time you book a roster flight.
- If the next flight has gone (booked by another pilot, or taken out of the schedule), FSA Companion builds the rest of the day again from where you are, still ending where the day started and away from airports you have already been to, and shows it for you to accept. A roster made with real-world routes may use them again here.
- The last flight of the roster says *"Roster complete"* and the roster is put away. Otherwise it stays, however long you take: pressing **Later**, or closing FSA Companion, keeps it for when you come back, until you clear it.

### Routes the airline does not fly yet

With **Also use real-world routes the airline does not fly yet** ticked, a built roster may include a route real airlines fly between two airports but this airline does not, from the same real-world figures as [Flight suggestions](#flight). The roster lists it as *"New route (you add it to the schedule)"*, and the schedule's own flights are always preferred. When you get to it, FSA Companion explains, then opens the same **Add to schedule** window as for a SimBrief plan, filled in. Check it and press **Add to schedule**; the new flight is then booked like any other. A new route can go to an airport the airline does not serve yet; the real-world figures also cover the busiest of those, so the roster can carry on from there. If your account may not add routes, the rest of the day is built again from the schedule instead.

## Tours

A tour is a set of flights flown in order, from airport to airport: the Nordic capitals in five flights, around the world in forty, the A380's great hubs, a 777 cargo run. There are more than 170, on the **Tours** tab, the last tab of the window.

A tour is separate from any booking. Join one, fly a leg, fly something else for a week, and come back: the tour is where you left it. There is no time limit.

Every airport on every tour has an ILS and a runway long enough for the tour's aircraft. That was checked when the list was built, so it holds whether or not you have a navigation database. Outside the skill tours, every one is an ordinary ILS: a glidepath between 2 and 4 degrees that leads straight to the runway. Airports whose approach is harder than that are left out, for example Innsbruck, where the localizer approach ends in a visual turn to the runway, and London City, with its steep glidepath. Only a tour of the kind Skill may include them. Such a tour says "with hard approaches" in the list, its details name the airports, and each leg into one says "a hard approach". A tour with a hard approach is never one of the month's featured tours.

### Finding a tour

- **Show** picks the list:
  - **Featured this month** (the default): six tours picked for the month, the same six for every pilot, a new set each month. The first is the **tour of the month**. Tours in season come first, for example ski airports in winter.
  - **My tours**: the tours you have joined and not finished, the newest first.
  - **All tours**: the whole list, by kind.
  - **Completed by me**: the tours you have finished.
  - **Flown by other pilots**: the tours other pilots of the airline are seen flying.
- **Kind** filters by kind of tour:
  - *Geography*: a country, a region, a set of capitals or islands.
  - *World*: around the world.
  - *Aircraft*: flown in one aircraft type, such as the A350, the A380, the 747 or the 777.
  - *Real world*: real flights and routes, such as the Alaska milk run.
  - *Historic*: famous routes of the past, such as the Kangaroo Route or Imperial Airways to Brisbane.
  - *Skill*: high airports, low visibility, hot weather.
  - *Seasonal*: winter sun, Christmas markets, cherry blossom.
  - *Fun*: football cities, the Grand Prix calendar and the like.
  - *Airline*: built from the airline's own schedule, one country in depth or a hub and its spokes.
- **Region** filters by part of the world.
- **Length** filters by short (up to 6 flights), medium (7 to 14) or long (15 or more).
- **Aircraft** filters by regional aircraft, narrow-body, wide-body, A380, tours flown in one aircraft type, or cargo tours.
- **Search** finds a word in the name or description, an airport code such as EKCH, or an aircraft such as A350.

Each line of the **Tours** list gives the tour's name, kind, region, number of flights, total distance and aircraft, then your own progress (*"you: 2 of 5 flown"*) and how many other pilots are flying it.

### One tour

Choose a tour and the list below it shows:

- what the tour is, its length and its aircraft;
- your own place in it: when you joined, how many flights are flown and which is next;
- every flight, **Leg 1**, **Leg 2** and so on: the two airports, the distance, and whether the airline has a scheduled flight for it (*"scheduled as BVI0123"*) or not (*"no scheduled flight: a charter, or add it to the schedule"*). Flown legs say *flown*, and the next says *your next flight*;
- the other pilots on the tour and how far each has got, and those who have completed it.

Enter on a tour moves to this list.

### Joining and flying

- **Join this tour** starts the tour. Flights count from the moment you join. On a tour you have joined the button is **Leave this tour**, which asks first, because the flights you have flown on it stop counting. On a tour you have finished it is **Join this tour again**.
- **Fly the next leg** books the tour's next flight. The same button is under **My tours** on the Flight tab, for the tours you have joined. If you have not joined the tour, it joins it first. It then goes through the usual steps:
  1. The airline's scheduled flights between the two airports are listed. Choose one and press **Book this flight**.
  2. If there is none, or you would rather, press **Book a charter instead**. A pilot who may add routes also has **Add it to the airline schedule**, which opens the usual window with the two airports filled in.
  3. If you are not at the departure airport, you are asked whether to move there, with the cost.
  4. If no aircraft is free there, you are offered one of the airline's aircraft to move there, with the cost.
  5. You choose the aircraft, the flight is booked, and you are offered SimBrief.

A leg counts when you file a flight between its two airports, whatever its flight number, scheduled or charter, booked from the Tours tab or anywhere else in the app. Legs count in order. A diverted flight does not count, because it did not land at the leg's airport: fly the leg again.

A tour flown in one aircraft type counts only in that type. An A350 tour flown in a 777 does not move on. Fly the next leg says so before you book and starts the aircraft list on the right type. Booked any other way in the wrong type, the booking's result and the Ready list say the flight will not count. A tour whose type the airline does not own is not joined.

On a cargo tour, load packages for the flight when there are any. The tour itself does not check them.

### After a flight

When a flight you file is a tour leg, FSA Companion says so: *"That was leg 3 of 8 of the Nordic Capitals tour. Next: Stockholm to Oslo."* When it is the last, it congratulates you, and the tour moves to **Completed by me**.

### Tours elsewhere in the app

- The **Ready list** on the Flight tab starts with *"Tour: this flight is leg 3 of 8 of the Nordic Capitals tour"* when your booked flight is your next tour leg, and the booking's own result says the same.
- **Latest flights** on the Airline tab adds the tour and leg to a flight that was one.
- **Live flights** and **Booked, in the hangar** add it to a flight in the air or booked that is its pilot's next leg. Other pilots' flights are named there once the Airline or Tours tab has been opened, because the Live flights tab reads nothing from FS Airlines itself. They are matched by the pilot's name.
- When another pilot's report comes in, the news adds *"That was leg 3 of 8 of the Nordic Capitals tour"* or *"Robin Kipp has completed the Nordic Capitals tour!"*

### Other pilots on tours

FS Airlines has nowhere to record that a pilot joined a tour, so FSA Companion works it out from the airline's logbook: a pilot is shown on a tour once they have flown its first two flights in order. One flight alone is too often a coincidence. A tour that starts out and back, such as a hub and its spokes, needs its first four, because an ordinary return trip would otherwise look like its start. A pilot who has joined a tour and flown fewer legs is therefore not shown yet. If more than 45 days pass between two of a pilot's legs, that run is taken as given up.

Your own tours are exact: they are kept on your computer from the moment you join.

### An aircraft another pilot may want

When you book an aircraft whose last flight was a leg of another pilot's unfinished tour in the last 14 days, FSA Companion asks first: *"Robin Kipp last flew N123AB 2 days ago, on leg 3 of 8 of the Nordic Capitals tour, and may be coming back for it. Book N123AB anyway?"* No is the default: for a scheduled flight it takes you back to the aircraft list, and for a charter nothing is booked and you choose another aircraft. Yes books it. The same question is asked before you move such an aircraft to another airport.

### New tours

New tours need no new version of FSA Companion: the list is kept on FSA Companion's GitHub page, and the app reads the latest copy at most twice a day. A tour you have joined keeps the airports it had when you joined, even if the list changes later.

Tours need no reads of their own from FS Airlines: they are worked out from the schedule, your flights and the airline's logbook, which the app reads anyway. Opening the Tours tab reads any of those that are out of date, as the other tabs do.

## Crew-centre messages

Messages to you on the FS Airlines crew centre (from FS Airlines itself, such as maintenance updates and aircraft sales, from airline managers, or from other pilots) appear in a window when they arrive, for example *"From FS Airlines, Dec 03, 00:29. There is an update to the maintenance on your aircraft. Boeing 747-8F D-PRLT. Maintenance has started."* Each line of a message is its own line in the window. The window appears only when FSA Companion is in front, never over the simulator; until then you hear the message and it waits for you. Nothing is checked during a take-off or landing; it waits until that is over.

FSA Companion notices new messages from the crew-centre pages it already reads, and otherwise looks every five minutes, all on the website, never using the shared API allowance. Reading them, here or on the website, marks them read on FS Airlines, and a message is never shown twice. **Read my messages** on the Airline tab shows your latest 60 messages, sent ones included (*"You to …"*). Turn the windows off in Settings, General tab.

## ACARS messages

Airline pilots get their paperwork and reports by ACARS, a text link between the aircraft and the airline. FSA Companion does the same during your flight. Each message arrives in the **ACARS messages** list on the Flight tab, under the In flight list.

**What is spoken and what is a message.** Anything you need to act on now is spoken in full: poor weather at the destination, a fuel warning, a hard landing, a penalty, the airline's policy, End flight being available. Everything else is an ACARS message, and every message is announced: a short, quiet chime and what it is, for example *"ACARS: VATSIM arrival ATIS, information Foxtrot."* or *"ACARS: company message, airline news."*, so that even in another window you know there is something to read. The announcement waits for anything already being said. Messages that arrive together chime and are announced once, so loading in does not set off a string of chimes, and the chime never sounds twice within 5 seconds. During the take-off and the landing (on the runway above 40 knots, climbing out below 2,500 feet, or in the last 1,500 feet of the approach) announcements wait, and come as soon as you are clear. Nothing is dropped.

**Reading them.** The list is newest first. Each line has the time and the type, *"(new)"* until you have read it, and *"answer needed"* when the company asks you something. Press Enter on a message, or Tab, to reach **Message**: a read-only text box that starts at the top of the message, so you can read it line by line, word by word or letter by letter and go back over one figure. Press Delete on a message to remove it from the list; the next one is selected. A deleted message is never sent again.

**Reading them from the simulator.** Press Ctrl+Alt+Shift+R from any program to hear a message in full without leaving the simulator. It reads the oldest message you have not read yet (of several that arrived together, the most useful first: the load sheet before the NOTAMs, the landing data before the alternates' weather), then says how many more are new, for example *"Landing data, 14:32 UTC. Landing data for Heathrow (EGLL), worked out by SimBrief. Runway 27L (planned): flaps 3, Vref 137 knots. … 1 more new message."* Press it again for the next. When everything is read, it reads the newest message, and each press within 30 seconds goes one further back. A message read this way counts as read. Change the key on the General tab of Settings. Ctrl+C copies a line; Ctrl+A then Ctrl+C copies the whole message.

**The messages, in the order they come:**

- **When the flight starts** (Fly! in the client), the departure package, announced once, for example *"ACARS: final load sheet, takeoff data, VATSIM departure ATIS, departure weather, flight plan and departure NOTAMs received."*:
  - **Final load sheet**: passengers, the weights from FS Airlines' briefing, the zero fuel weight to load the aircraft to, the fuel from your SimBrief plan and FS Airlines' estimate, and the planned takeoff weight.
  - **Takeoff data**: see below.
  - **Departure ATIS**, on the network you fly on (see ATIS below), when there is one.
  - **Departure weather**: the latest report and forecast in words.
  - **En-route weather warning**, only when a SIGMET affects your route (see En-route weather below).
  - **Flight plan**: the planned runways, the route, the cruise level and any step climbs, the cost index, the distance and flight time, the average wind, the alternates, the fuel (taxi, trip, contingency, alternate, final reserve, extra, block, and planned takeoff and landing fuel), and whether any SIGMET affects your route.
  - **Departure NOTAMs**: see below.
- **Off blocks report**, when the aircraft moves off the stand: the time, the fuel on board, and with a SimBrief plan, the planned time and how early or late you are.
- **Departure ATIS updated**, each time the departure ATIS changes before you take off.
- **Airborne report**, at take-off: the time, your taxi time against the plan and the fuel. It is in the list straight away, but announced only once you are through 10,000 feet (or at cruise, or 15 minutes after take-off, if that comes first), because nothing in it is needed in the climb. Everything else, such as a stand change or a holding message, is announced as usual. With a SimBrief plan for the flight it also says where the fuel stands against the plan: the take-off fuel against the planned take-off fuel, the taxi fuel used against the plan's, and the landing fuel that gives if the trip burns as planned, for example *"Take-off fuel: 23,300 kg, plan 23,682 kg: 380 kg less than planned."*
- **Schedule report** and the first **fuel check**, together, on reaching cruise (as FSA Companion judges it, see [On time](#on-time)): how the flight is going and when you are expected on blocks, and your fuel against the plan (see Fuel checks below). More fuel checks come halfway and at the top of descent, at least 15 minutes apart. Then a **schedule update** each time that moves another 15 minutes behind or ahead, and when you are back on schedule (the rules are in [On time](#on-time)).
- **Delay reason requested**, once a flight, only when you are running 15 minutes or more late on reaching cruise, or arrive more than 15 minutes late. Under the message is **Reason for the delay**, with the choices air traffic control, weather, a late inbound aircraft, a technical problem, passengers or baggage, fuelling or ground handling, ground congestion, a simulator or software problem, running late yourself, and other. Choose one and press **Send reason** (Alt+N). The reason goes into the flight debrief and your on-time record, and once you have given the same reason twice, My career on the Logbook tab says which reason you give most.
- **En-route weather warning**, whenever a new SIGMET affects the route still ahead (looked for every 20 minutes until the descent).
- **Before the top of descent**, the arrival package, announced once: the **landing data**, the **arrival ATIS** on your network, the **arrival traffic** when you fly on VATSIM (the aircraft heading for your destination within 300 nautical miles, nearest first, and how busy that is: *"Busy: expect holding or long vectors."* with 8 or more within 100 miles, *"Steady traffic"* with 4 to 7), the **arrival weather**, the **alternate weather** for your plan's alternates, and the **arrival NOTAMs** for the destination and the alternates. It comes 200 nautical miles from the destination, or earlier when your SimBrief plan's top of descent is further out (30 miles before it), and at once if the client already shows the descent. It never comes in the climb-out: on a short flight it waits until you pass 10,000 feet or reach cruise. On a diversion it is for the new airport, without the landing data and alternates, which were worked out for the planned one.
- **Arrival stand allocation**, at the same point, from VATSIM, VATSIM UK or SayIntentions (see [Stand suggestions](#stand-suggestions)), and **Arrival stand changed** if the stand is taken before you get there, or SayIntentions changes it.
- **Arrival ATIS updated**, each time the arrival ATIS changes, until you are on blocks. If no ATIS was broadcasting when the package came, the first one to appear arrives as soon as it does.
- **Runway change**, from 400 miles out (in cruise or descending) until 20 miles out, when the ATIS on your network stops giving the landing runway you were given (your plan's, or the last runway change's): the runway ATC gives now and its figures only, so you can brief it in cruise. For example *"Runway change at Kastrup: the VATSIM ATIS now gives runway 4R for arrivals, not runway 22L, the one in your plan."*, then that runway's landing distance available and ILS, flaps and Vref, the landing distances needed, a caution first if the runway is shorter than them, and the wind on it now. The figures come from your SimBrief plan's landing report, or without it from the navigation database. It must be seen on two looks in a row, half a minute apart, so an ATIS changing over is not a runway change, and only runways the airport really has count. The arrival package's landing data then leads with that runway.
- **Oceanic crossing**, with the departure package, when your plan crosses the North Atlantic (Shanwick, Gander, Reykjavik, Santa Maria or New York Oceanic): the oceanic control area, the entry and exit points and your estimated entry time, the track or random route, the level and Mach number, and what to do on your network. On VATSIM there is no oceanic clearance to wait for any more: you send an oceanic request (RCL) in natTrak (nattrak.vatsim.net) 30 to 90 minutes before the entry point, and the message gives every field for it, including the TMI. With SayIntentions, you request it from SayIntentions' oceanic controller.
- **Oceanic request reminder**, about 75 minutes before the entry point, with the request filled in (late is flagged: natTrak refuses a request less than 15 minutes before entry). **Oceanic entry**, 10 minutes before: the SELCAL check, the logon codes (CZQX, EGGX or NATX), squawk 2000 ten minutes after entering, position reports, keeping the Mach number and level, the optional 1 or 2 mile offset to the right (SLOP) and the contingency procedure. A **Position report** ready to read as you pass each oceanic waypoint (*"Shanwick Radio, BVI123, position 57 north 20 west at 1235, flight level 360, estimating 57 north 30 west at 1310, next 57 north 40 west."*), and **Oceanic exit** 5 minutes before leaving it. After a restart, waypoints passed meanwhile are not sent in a burst: only the latest.
- **Arrival weather update**, when the destination's weather is looked at again 80 miles out and a newer report has come out, with what has improved first when it was poor before.
- **Weather warning**: poor weather at the destination is spoken in full the moment it is found, with the airports nearby that have better weather, and kept as a message so you can read it again.
- **Airline news**: another of the airline's pilots' flight reports, while you are flying, announced as *"ACARS: company message, airline news."* You still hear another pilot start a flight or land in one short sentence.
- **Landing report**, at touchdown: the time against the plan, your touchdown rate as FS Airlines recorded it, whether the approach was stable at 1,000 and 500 feet (*"Approach: stable at 1,000 and 500 feet."*, or what was not), the penalties so far and the fuel, announced once you have slowed below 40 knots.
- **Arrival report**, when you have parked with the parking brake set: on blocks against the plan, the verdict, and the fuel: the trip fuel from take-off to landing against your SimBrief plan's trip fuel, the landing fuel against the plan's, and the fuel used gate to gate.
- **Aircraft upset**, when FSA Companion has paused the simulator because the aircraft upset (see [Upset pause](#upset-pause)).
- **Flight data exceedance**, whenever your flying goes past a limit an airline's flight data monitoring would flag. Real airlines check every flight's recorded data this way. FSA Companion watches for: bank over 35 degrees (over 30 below 1,000 feet, over 10 below 100 feet), pitch over 20 degrees nose up or 10 nose down, over 1.8 g or under 0.5 g, descending faster than 1,000 feet per minute below 1,000 feet with the gear down, the gear still up below 500 feet while descending, taxiing faster than 30 knots for 20 seconds, and faster than 20 knots in a turn. That taxi limit is stricter than FS Airlines' own (25 knots for a whole minute), as airlines' own monitoring is. A take-off or landing roll is not taxiing: the taxi checks start 20 seconds after you slow below 45 knots. Each has to last a few seconds, so a bump or a gust never counts. The message says what was seen, for example *"Flight data: bank angle 41 degrees at 2,300 feet. Please watch your bank angle. This has been recorded and will be reported to BVI HQ with your flight report."* The flight's events are also written automatically into the FS Airlines client's report comment, after anything you typed there yourself, for example *"Flight data (FSA Companion): bank angle 47 degrees at 3,000 feet, 14:02 UTC."*, so they are filed with the report on FS Airlines, where the airline's managers see them. Each event is listed with the worst value it reached.

**Weather request.** Under the list, type any airport's four-letter code in **Weather request, airport (ICAO)** and press Enter or **Request weather** (Alt+Q). Its report, forecast and ATIS (SayIntentions' or VATSIM's) arrive as a message at the top of the list, just as a real ACARS weather request does.

**ATIS.** The ATIS comes from the network you are flying on. With SayIntentions running, it is SayIntentions' ATIS for your departure and destination. Otherwise, when you are connected to VATSIM, it is the VATSIM ATIS (an airport with separate arrival and departure ATIS gets the right one for each end). Flying offline, there is no ATIS, and the weather messages carry the latest report instead. The network is worked out again at every look, so a flight can change network part way: VATSIM for the departure and SayIntentions for the arrival, or the other way round. SayIntentions counts only while its program is running (closing it counts at once, not ten minutes later), and VATSIM while the pilot is seen on the network. With both at once, the one you were already on stays, so the messages do not swap back and forth. An ATIS from the other network is never called *updated*: it arrives as that network's ATIS. A runway change across networks still counts as a runway change and names where it came from. The ATIS is watched every half minute: at the departure from the flight's start until take-off, and at the destination from the arrival package until you are on blocks. A new information letter arrives at once, for example *"ACARS: VATSIM arrival ATIS updated, information Golf."* It is read in words (*"Temperature 2, dew point minus 1. Transition level 60."*), with the ATIS as broadcast last when it reads differently (a SayIntentions ATIS is already in words, so it is given once).

**Fuel checks.** Airline crews check the fuel against the plan along the route. FSA Companion does it on reaching cruise, halfway, and at the top of descent (a halfway or top-of-descent check within 15 minutes of the last one waits or is skipped), from your SimBrief plan's fuel figure for that point and the fuel on board in the simulator: for example *"Fuel on board 7,750 kg, plan 7,300 kg: 450 kg above plan. Expected landing fuel about 5,760 kg (planned 5,306 kg)."*, with the plan's minimum for that point. If the fuel is below the plan's minimum, or the expected landing fuel is less than the alternate fuel plus the final reserve, that is spoken in full straight away, and kept in the message. Fuel checks need a SimBrief plan for the flight, and stop on a diversion, because the plan's figures no longer apply. Each check also compares the wind with the plan's forecast at that point, as a head or tailwind along your track: *"Wind now 270 at 60 knots, a headwind of 60 knots. The plan's forecast here: 270 at 20 knots, a headwind of 20 knots. That is 40 knots more against you than planned. If it stays like this to the top of descent: about 3 minutes later than planned, with about 140 kg less fuel at landing than this check expects."* Within 10 knots it says *"Winds as forecast."*; more than 4,000 feet from the plan's level there, it does not compare.

**Step climbs.** When your SimBrief plan climbs to a higher level during the cruise, a **Step climb** message comes about 40 nautical miles before the waypoint where the climb starts, for example *"Step climb ahead: your plan climbs to flight level 380 at GOTNA, about 40 nautical miles ahead."* It gives your present level, how long the plan stays at the new one, and reminds you to ask ATC first when you fly with ATC. SimBrief's levels are not all real step climbs: across some boundaries it plans a descent and a climb back. So a climb is only announced when it takes you higher than the flight has been so far, by 1,000 to 6,000 feet, and the plan then stays there for at least 20 minutes. A climb back to a level you were at before, a short hop up and down, and every descent are left alone. If you are already at the new level or within 500 feet of it, for example because ATC climbed you early, nothing is sent. Nothing is sent in a holding pattern or after a diversion either. Each step is announced once.

**Holding.** FSA Companion notices a holding pattern from your track: you fly back over your own path, having turned more than a full circle the same way, and keep doing so. That takes until early in the second lap, so it is not instant. A single orbit for spacing, vectors, a course reversal and a go-around circuit are not taken for a hold. It does not look below 2,500 feet above the ground or in the first 10 minutes after being that low. When it finds a hold, a **Holding fuel** message comes: the fuel on board and what you are burning, what it takes to reach the destination and land from where you are, your plan's alternate fuel and final reserve, and so the least fuel to leave the hold with. Then how much you can burn in the hold before that, in kilograms or pounds and in minutes, with the time on the clock. The message ends with the weather now at the destination and at your plan's alternates, with how far each alternate is from you. Every doubt is settled on the careful side: the fuel to the destination is the larger of the plan's figure and an estimate at your present burn, the minimum is rounded up, and the spare fuel and minutes are rounded down. While you hold, you are told aloud when about 5 minutes of holding fuel are left (when your present burn is known and there were at least 10 minutes to spare), and again when you reach the minimum. If there is nothing to spare when the hold is found, or under 10 minutes, you hear it at once in full. The sums need a SimBrief plan for this flight with its fuel figures; without one, or after a diversion, the message says so and gives only the fuel on board, the burn and the weather. When you leave the hold a short note says how long it lasted, and the landing report gives the holding time for the flight.

**En-route weather.** A SIGMET is a warning of severe weather (thunderstorms, severe turbulence, severe icing, mountain waves, volcanic ash and the like) over an area, between two levels, for a time. Hundreds are in force around the world at any moment. FSA Companion reads them from the public aviation weather service and tells you only about those that will genuinely affect you: your route still to fly must pass through the area, at the altitude your SimBrief plan has you at there (within 1,000 feet of its levels), while the SIGMET is in force (from half an hour before it starts). The message says what it is, the levels, the region and how long it lasts, then where you meet it, for example *"Your route goes through it near GOTNA at flight level 370, around 16:20 UTC."*, with the SIGMET as issued last. Each SIGMET is sent once, and a reissue of it for the same hazard and area is not sent again. This needs a SimBrief plan for the flight.

**Takeoff and landing data** come from your SimBrief plan's takeoff and landing report, so they need a SimBrief plan for the same two airports. The planned runway comes first, in full:

- takeoff: flaps, the thrust setting in words (for example *"derate 2 with an assumed temperature of 52 degrees (D-TO2)"*), V1, VR and V2, the runway length, then on its own line how much runway an engine failure at V1 needs to stop or to continue, the wind on the runway as planned and now (both saying which side the crosswind is from), and the ILS for a return;
- landing: flaps and Vref, the landing distance available, the **suggested autobrake** (see below), the landing distance on a dry and on a wet runway with the braking SimBrief planned, then with the required safety margin, the wind on the runway as planned and now, the ILS, and, when another runway is clearly more into the wind now, which one.

**Suggested autobrake.** SimBrief's flight plan gives the landing distance only with maximum manual braking and reverse thrust, the figure aircraft are certified with, which nobody uses on a normal landing. Its autobrake figures come from its separate performance calculator, which apps cannot read. So FSA Companion estimates them: it works out the distance for each of your aircraft's autobrake settings from that setting's typical deceleration, added onto SimBrief's maximum-braking figure so the weight, speed and wind still count, and suggests the lowest setting that stops with a 15 percent margin, for example *"Suggested autobrake: LO (estimated from SimBrief's figures). Landing distance about 7,520 feet, leaving about 3,610 feet of the runway."* On a wet runway (when SimBrief planned one) it uses SimBrief's wet figure, and the wet runway limits the higher settings. When no setting leaves the 15 percent margin, it names the highest setting that still stops and says *"That is less than the usual 15 percent margin: be ready to brake manually."* It covers the Airbus, Boeing and MD-11 airliners; other aircraft get no suggestion. It is an estimate, not the manufacturer's figure.

Then **If using another runway, the likeliest first:** every other runway SimBrief worked out, one line each, the one most into the wind now first and a tailwind runway last (with no weather report, SimBrief's planned wind decides; between equals, the longest comes first). "Now" means the latest weather report, worked out against each runway's direction, so it tells you what the wind is doing on the runway, not just what SimBrief expected. Distances are in feet and metres, or just one of them if you choose so in Settings (**Runway lengths and distances**). These are SimBrief's figures for its planned weights: check them against your aircraft's own performance tool.

**NOTAMs** come from your SimBrief plan too. A plan carries hundreds, most of them for the regions the flight crosses and many about cranes, frequency paperwork, chart corrections, VFR routes and military procedures. FSA Companion keeps only those for your departure, destination and alternates that are in force during the flight and that matter to an airliner: runway closures and limits, the ILS and other navigation aids, the airport itself, taxiways, aprons, stands, de-icing, and the instrument procedures you will fly (no arrival procedures in the departure NOTAMs, and no departure procedures in the arrival ones). The most important come first, and those naming your planned runway, at either end, lead, for example *"Planned runway 22R: Runway 04L/22R closed. Until 18 December 05:00 UTC."* In the arrival NOTAMs, when a runway change message has told you ATC is landing on another runway than the plan's, the notices about that runway lead instead and begin *"Runway in use 27L:"*. The abbreviations are written out ("TWY H1 CLSD" becomes "Taxiway H1 closed"), and each airport ends with how many were left out. At most 8 are given for the departure or the destination and 4 for an alternate; all of them are in your SimBrief briefing.

**Weather** is the airport's latest report (METAR) and forecast (TAF) from the public aviation weather service, read out in words: wind, visibility, runway visual range, weather, cloud, temperature and dew point, pressure in hectopascals and inches, and each forecast period, for example *"From the 2nd at 09:00 UTC to the 2nd at 11:00 UTC, becoming: cloud: broken at 600 feet."* The reports as issued come last.

The messages are kept on this computer for the whole flight, so if you restart FSA Companion it carries on with them, without chiming for them again, and they stay until your next flight starts. On the FS Airlines tab of Settings, **Say when an ACARS message arrives** turns the spoken type off and **Play the ACARS chime when a message arrives** the chime; the messages still arrive in the list either way. The chime is the file Sounds\acars.wav in the FSA Companion folder, a short quiet two-note tone made for FSA Companion. Replace it with any WAV file of your own with the same name if you prefer another sound.

## Upset pause

If the aircraft upsets while you are 10,000 feet or more above the ground, FSA Companion pauses the simulator and says why, so if you have stepped away you come back to an aircraft you can still recover, not a crash. For example *"Aircraft upset: the wings rocking and the speed falling, 13 knots in a minute at flight level 340, 281 knots. Simulator paused. Recover the aircraft, then unpause."* During an FS Airlines flight an **Aircraft upset** ACARS message keeps the figures and the recovery steps.

It pauses for:

- bank beyond 40 degrees, or pitch beyond 25 degrees nose up or 15 nose down, for 2 seconds;
- descending faster than 8,000 feet a minute for 3 seconds (faster than an emergency descent);
- the stall warning;
- the upset building: the wings rocking side to side (past 15 degrees each way, three times in 20 seconds) while the speed falls 12 knots in a minute. Slowing down on its own never counts, so slowing for a hold or a speed restriction is never paused. An aircraft can lose its speed this way with the autopilot still holding the altitude and the bank never staying past 40 degrees, until it stalls. On a real flight that ended in a stall, this would have paused it at 281 knots, about 80 seconds before the stall.

It pauses once. After you unpause, it does not pause again until the aircraft has flown calmly for a minute (bank under 25 degrees, no steep pitch, under 3,000 feet a minute, no stall warning), so it never interrupts your recovery. Nothing below 10,000 feet above the ground is checked, so approaches, take-offs and low flying are never paused. Turn it off on the FS Airlines tab of Settings: **Pause the simulator if the aircraft upsets from 10,000 feet up**.

## Destination weather

When you are 200 nautical miles from your destination, and once more at 80, FSA Companion reads the destination's weather report (METAR) from the public aviation weather service, which costs none of the FS Airlines allowance. The In flight list then has a line such as *"Weather at Kastrup: visibility 6 kilometres, cloud at 400 feet, wind 190 at 11 knots"*.

If the weather is poor you hear a warning, with up to two airports within 150 nautical miles of the destination to go to instead, for example *"Weather warning for Charles-de-Gaulle: cloud at 100 feet. You may need to divert. Better weather nearby: Brussels National, EBBR, 136 miles from it, visibility 10 kilometres or more, no low cloud, wind 190 at 10 knots, landing there with about 3,300 kg after a missed approach. Its runway is long enough for your A320."* To divert, press **Divert!** on the Flight tab; the nearby-airport list there shows the weather too. The warning is also kept as an [ACARS](#acars-messages) message to read again. At the second look, a newer report comes as an **Arrival weather update** message, which starts with what has improved when the weather was poor before. The full arrival weather, with the forecast, the ATIS and the alternates' weather, comes in ACARS before the top of descent.

- **Poor** means: visibility under 800 metres, a cloud ceiling under 200 feet, 35 knots of wind or gusts of 45, or a thunderstorm, freezing rain, a funnel cloud, volcanic ash or a sand or dust storm at the airport. Only the present weather counts, not the forecast part of the report.
- **The airports suggested** have a runway long enough for your aircraft type (or, for a type FSA Companion does not know, at least four fifths as long as the shorter of your departure's and destination's longest runways), and a weather report that is not poor. With a SimBrief plan for the flight, only airports you can reach with the final reserve still in the tanks after a missed approach at the destination are suggested, each with the fuel you would land with; a better one beyond that is named as beyond your fuel. Clearly good weather (5 kilometres, no ceiling under 1,000 feet, light wind) is preferred over nearer airports that are only just above the limits. An airport with no weather report is never suggested.
- It needs a navigation database, and it is a suggestion only: the decision, and FS Airlines' rules about diverting, are yours. Turn it off in [Settings](#fs-airlines-tab).

## Wrapped

Your month with the airline, wrapped up, in one window you read line by line: how many flights and hours, the distance (and how far round the world that is), passengers and cargo, your aircraft of the month, your most visited airport, airports and countries new to you, your favourite route, your longest flight, your smoothest landing and average landing rate (and, with a smile, the hardest one), your busiest day, your pay and what you earned the airline, your average rating, a title for the kind of pilot you were (the Butter Chef, the Long-Hauler, the Globetrotter, the Commuter and so on), how it compares with the month before, and, when the airline's log reaches back to the start of the month, where you came among the airline's pilots by hours flown.

In the first ten days of a month, the first time you start FSA Companion, last month's Wrapped comes up by itself, after the welcome and the week's competition news have been spoken. In January it is the whole of last year, with your busiest month. It shows only when FSA Companion is in front, never over the simulator; otherwise you hear that it is ready and it waits. It needs nothing from FS Airlines: it is made from your flights FSA Companion already keeps. A month you did not fly brings nothing.

**Goals.** A month's Wrapped ends with three goals for the next month, set from your own flying, for example *"Your goals for December, if you are up for it: 1. Fly 26 hours, beating November's 23 hours. 2. Bring your average landing under 200 feet per minute; it was 215 in November. 3. Land at 3 airports you have never been to."* The first is always a little more time in the air than this month, the second your landing average (bring it down, or keep a good one), and the third something to explore, taking turns by month: new airports, a new country, a longer flight, or a type you did not fly. The next month's Wrapped says how you did, goal by goal (*"Met: fly 26 hours, beating November's 23 hours. You: 31 hours."*). Nothing is stored for this: the goals are worked out again from your flights. A year's Wrapped has no goals.

**Wrapped** on the Airline tab opens it whenever you like: last month, this month so far, this year so far, or last year. This month so far shows how you are doing against this month's goals.

## Settings

Open Settings with **File, Settings** or Ctrl+Comma.

### FS Airlines tab

- **Speak FS Airlines flight events**: the phases, touchdown and report.
- **Say when an ACARS message arrives**: its type only. On by default. See [ACARS messages](#acars-messages).
- **Play the ACARS chime when a message arrives**. On by default.
- **ACARS schedule updates in cruise**: at most every 30 minutes (the default), at most every hour, or off. The schedule report on reaching cruise comes either way. See [On time](#on-time).
- **Quiet on the approach: hold news that can wait**: off, or below 3,000, 5,000 (the default) or 10,000 feet above the ground. On the way down below that height, news that can wait is not spoken: other pilots' flights starting and ending and their reports, airline and competition news, and schedule updates. Penalty warnings, stand news, the FS Airlines client's questions, the touchdown and everything else about your landing are spoken as always, and ACARS messages still arrive in the list at once. When the landing roll is over, or after a go-around, what was held is said in one go: *"3 messages held during the approach: ..."*. It never applies in the climb.
- **Warn before FS Airlines penalties**.
- **Speak the flight report after it is uploaded**.
- **Fix the FS Airlines client's screen reader labels**.
- **Start the FS Airlines client when FSA Companion starts**, **Log the FS Airlines client in automatically**, **Set the FS Airlines client's fueling method to Read Only**, **Switch off the FS Airlines client's autosave**, and **Hide the FS Airlines client in the system tray**. All on by default: see [The FS Airlines client starts and hides by itself](#the-fs-airlines-client-starts-and-hides-by-itself).
- **BVI virtual's never-submit rules**: for BVI virtual this is a read-only box saying the two rules below are always on, at 800 feet per minute. They cannot be changed: see [The airline's policy](#the-airlines-policy). The two settings below appear only when you have entered another airline's ID.
- **Exit the FS Airlines client after a landing harder than the limit, so the flight is not submitted**, and the **Hard landing limit, feet per minute** (800). On by default.
- **Exit the FS Airlines client after a penalty the airline's policy says must not be submitted**: wrong airport, crash and the others listed there. On by default.
- **Press OK on the FS Airlines client's messages for me when I have not answered within a minute**. On by default. Questions with a choice are never answered for you.
- **Warn me when the destination's weather is poor, with nearby airports that have better weather**. On by default: see [Destination weather](#destination-weather).
- **Airline ID** and **Airline API key**. Leave both blank for BVI virtual. To use another airline, type its ID and an API key from that airline. An airline's administrator creates keys in the airline's settings on the FS Airlines website, under Api Key Management. Ask for a developer key. A key only works for the airline that created it.
- Your FS Airlines **username** and **password**, and the **Test connection and sign-in** button.
- Your **SimBrief username**: the Flight tab books from your latest SimBrief plan with it. Leave it blank if you do not use SimBrief.

### General tab

- **Speech output**: **Screen reader (NVDA, JAWS and others)** or **Windows speech (used only when no screen reader is running)**. While a screen reader is running, FSA Companion always speaks through it, whichever is chosen; Windows speech is what you hear when none is running.
- **Use the global hotkeys**: on by default. Below it, choose the **Hotkey modifier keys** (Ctrl+Alt+Shift, Ctrl+Alt, Ctrl+Shift or Alt+Shift) and the **Key that shows this window**, **Key that speaks the status** and **Key that reads ACARS messages** (a letter, a number or F1 to F12). The standard keys are Ctrl+Alt+Shift+A, Ctrl+Alt+Shift+S and Ctrl+Alt+Shift+R, which are least likely to clash with the simulator, MSFS Blind Assist or your screen reader. On some keyboards Ctrl+Alt is the AltGr key, so a Ctrl+Alt hotkey can stop you typing a character. If another program already uses a key you chose, FSA Companion tells you.
- **Check for a new version when FSA Companion starts**: on by default. The offer lists what is new; **Help, What's new** shows the whole changelog at any time. When a newer version is out, FSA Companion asks whether to update now; Yes downloads it, closes FSA Companion and starts the new version. Nothing is sent about you; it only asks GitHub for the latest release. **Help, Check for updates** checks at any time and offers the same. If FSA Companion cannot write to its own folder (for example in Program Files), it offers the download page instead.
- **Speak and show the friendly competition**: places climbed, personal bests, firsts and milestones after a flight, other pilots' reports and landing achievements as their flights come in, and the Monday recap and who passed you at start (each in a window too). On by default: see [The friendly competition](#the-friendly-competition).
- **Say when another pilot of the airline starts a flight or lands**: on by default. See [What you will hear](#what-you-will-hear). The Live flights tab lists them either way.
- **Show new crew-centre messages in a window when they arrive (spoken when FSA Companion is not in front)**: on by default. See [Crew-centre messages](#crew-centre-messages).
- **Suggest a stand the booked aircraft fits, at departure and on arrival**: on by default. See [Stand suggestions](#stand-suggestions).
- **Check suggested stands against VATSIM, so a stand another pilot is parked on is not suggested**: on by default. Without it, stands are suggested from the navigation database alone.
- **Say which airports have ATC online on VATSIM when I book, and suggest flights to them in Flight suggestions**: on by default. When you book a scheduled flight, the confirmation ends with who is controlling at each end, for example *"Ground and tower online on VATSIM at Heathrow (EGLL), with London Control above. No controller at Kastrup (EKCH), but Kobenhavn Control is covering it from above on VATSIM."*, or *"No ATC on VATSIM covering Kastrup (EKCH) right now."* It is a note, not a warning. See [VATSIM](#vatsim) for how coverage is worked out.
- **After a report is filed, open the flight debrief**: on by default. See [The flight debrief](#the-flight-debrief).
- **Pause the simulator if the aircraft upsets from 10,000 feet up**: on by default. See [Upset pause](#upset-pause).
- **When I book a scheduled flight with Find a flight, update that flight's route and times in the airline schedule from my SimBrief plan**: on by default, and it only does anything if your account may edit the schedule. See [Flight](#flight).
- **Weights**: the unit for every weight FSA Companion shows or says, fuel, cargo, packages, the load sheet, the fuel checks and every ACARS message. **As my FS Airlines account** (the standard) uses the unit your account is set to on the FS Airlines website, the same as the client's own pages. **Kilograms** or **Pounds** always use that unit, whatever the account says.
- **Runway lengths and distances in the takeoff and landing data**: **Feet and metres** (the standard), **Feet** or **Metres**. One unit makes the busiest lines about half as long.
- **When FSA Companion starts, say your pilot location and who leads the standings this week**: on by default. It needs your FS Airlines sign-in. With a navigation database the airport is named as well as its code.
- **Navigation database**: optional. With one, airports are named instead of shown as codes, and you get the landing-runway suggestion, the nearby-airport list when diverting, and the low-altitude warning. FSA Companion finds the database MSFS Blind Assist builds by itself, so you only need this box if yours is somewhere else. Without one, everything else works normally.

## The navigation database

A navigation database is optional. FSA Companion uses the one [MSFS Blind Assist](https://github.com/oasis1701/msfs-blind-assist) builds, so if you use MSFS Blind Assist and have built its airport database, there is nothing to do: FSA Companion finds it by itself, for whichever simulator is running.

With it, you get:

- airport names instead of bare codes, in every list;
- the landing-runway suggestion on the Flight tab;
- the departure and arrival stand suggestions;
- the list of nearby airports on the client's divert page;
- the warning for flying low away from both airports.

Without it, everything else works normally. If your database is somewhere unusual, choose it on the General tab of Settings.

## If something goes wrong

- **The client's page does not appear on the Flight tab.** It appears once you have a flight and the FSAirlines client is running. Start the client; FSA Companion finds it within a few seconds.
- **"Windows English text recognition is not installed."** FSA Companion reads the client with Windows' own text recognition, which needs English. Open Windows Settings, Time and language, Language and region, and add English (United States). Or, in PowerShell opened as administrator, run `Add-WindowsCapability -Online -Name Language.OCR~~~en-US~0.0.1.0`. Then restart FSA Companion.
- **"Could not read the FS Airlines client's window."** Make sure the client's window is not minimized. Hidden in the tray by FSA Companion is fine: it is not minimized, only moved off the screen.
- **"The FS Airlines client has stopped tracking."** Hold your altitude and keep flying; FSA Companion is already trying to wake it. If it stays silent, choose **File, Show the FS Airlines client** and press a key in its window, which wakes it too. Afterwards, please send companion.log: it records what the client was doing.
- **The client keeps asking you to log in.** Log in once in the client itself, then FSA Companion's automatic login takes over from the next start.
- **The website tabs say to sign in.** Enter your username and password on the FS Airlines tab of Settings and press Test connection and sign-in.
- **"FS Airlines has used up FSA Companion's shared allowance for now."** Every copy shares the airline's key, and its daily allowance has run out. The tabs keep showing what was last fetched, booking, flight tracking and the penalty guard still work, and FSA Companion tries again by itself every half hour. Closing FSA Companion while you are not using it helps the allowance last.
- **"FS Airlines refused the airline's key."** The key has been replaced or is for another airline. Ask the airline for a new developer key and enter it in Settings.
- **No penalty warnings.** They need the simulator. The status hotkey (Ctrl+Alt+Shift+S unless you changed it) says whether it is connected.
- **"SimBrief does not know that username."** Check your SimBrief username in Settings: it is the name you sign in to SimBrief with, not your email address.
- **An update did not install.** The file update.log in the log folder says what happened. You can always download the new zip and extract it over the old folder.
- **Something else seems wrong.** Choose **Help, Save logs for support**: it puts one zip on your desktop, named for example *FSA Companion logs 2026-12-01 1530.zip*, with FSA Companion's logs and the FS Airlines client's last three logs (they show when it froze and what it recorded). Send that file to whoever helps you. Your usernames, passwords and settings are not in it. **File, Open the log folder** opens the folder itself. Your key and password are never written to it. All of FSA Companion's files live in %APPDATA%\FSACompanion.

## For developers

FSA Companion is C#, .NET 10 and Windows Forms. It includes code from [MSFS Blind Assist](https://github.com/oasis1701/msfs-blind-assist) (speech, accessible controls) and is licensed under the GNU GPL version 3, like MSFS Blind Assist.

- Build: `dotnet build FsaCompanion.slnx -c Release`
- Test: `dotnet test tests/FsaCompanion.Tests/FsaCompanion.Tests.csproj`
- Release: push a tag such as `v1.0.4`. The release workflow builds a self-contained package and attaches the zip to a GitHub release.
- The built-in BVI virtual key is not in the source. The release workflow adds it from the repository secret `FSA_API_KEY`. For a local build, put the key alone in a file called `fsa_api_key.txt` beside the solution (it is git-ignored). A build without either has no built-in key, so it needs one entered in Settings.

The rules the code follows are in [docs/design.md](docs/design.md).
