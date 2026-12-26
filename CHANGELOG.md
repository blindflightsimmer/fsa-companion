# FSA Companion changelog

Newest first. FSA Companion shows the entries newer than your version when it offers an update, and the whole list under Help, What's new.

## 1.49.1 - 26 December 2026
- Fixed: Find a flight, with Show real-world routes ticked, said an airport had no real-world routes "in the file yet", as if waiting would help. For some airports, such as Shanghai Pudong, the airport has been read and nothing was seen, because no volunteer's receiver covers it. The message now says that.

## 1.49.0 - 26 December 2026
- New: FSA Companion saves the SimBrief plan for your booked flight. SimBrief only gives out your latest plan, so planning another flight used to take away this flight's off-blocks time, fuel and route, and the Ready list said your plan was for other airports. The saved plan is now used instead, and the Ready list says so and names your latest plan.
- A changed or new plan for your booked flight always replaces the saved one. The saved plan is deleted when the flight is reported or you cancel it.
- The saved plan is also used when SimBrief cannot be reached. The Flight tab must have read the plan once while the flight was booked.

## 1.48.4 - 25 December 2026
- Fixed: an icing or turbulence warning that only your descent goes through told you to stay at your cruise level until you were past it, and said your cruise was in the area. A flight to Shanghai at flight level 380 was told that about icing between 5,000 feet and flight level 200 around Shanghai itself. The warning now says that it is on your descent, what to switch on before you descend into it, and about how long the descent is in it.
- When dispatch advises a level above the weather and your descent still goes through it, the message now says so.

## 1.48.3 - 24 December 2026
- Fixed: after a flight with step climbs, the debrief counted everything up to your highest level as the climb, for example *"Climbed to flight level 400 in 8 hours 3 minutes"*. The climb now ends at your first cruise level, the cruise covers all your levels, and a new line lists each step climb and when you made it.
- Fixed: after a step down in the cruise, the debrief could give your top of descent far too early.

## 1.48.2 - 24 December 2026
- Fixed: with SayIntentions, your arrival stand was announced as soon as SayIntentions picked one, which can be before you have even left. It now comes on arrival, with the arrival package, the same as a VATSIM stand: from 200 miles out, or a little before the top of descent when that is further. If SayIntentions changes the stand after that, you are told straight away.

## 1.48.1 - 24 December 2026
- Fixed: an ocean crossing could name the wrong oceanic centre. A flight entering at GOMUP for Reykjavik was told Reykjavik all the way, but Shanwick has the first part of it, up to 61 north. FSA Companion now names every centre on the crossing in order, and each position report is addressed to the one that has that waypoint.
- The oceanic entry message now says that the 1 or 2 mile offset to the right starts once you are past the entry point, not when the message arrives.

## 1.48.0 - 23 December 2026
- New: FSA Companion talks you through ending a flight. End flight only opens the report's page, and the client said nothing about it, or about being frozen while the report goes. You are now told that the report is not sent yet and which button sends it, when it is being sent, when FS Airlines is slow to answer, and if there is no answer after 2 minutes. *"FS Airlines report uploaded"* still means it is done.
- Pressing End flight or Next in FSA Companion while the report is being sent now says so, instead of adding another press for the client to deal with later.
- Fixed: an aircraft FS Airlines offers only a standard transfer for could not be moved. FSA Companion said FS Airlines did not quote the transfer. It now offers the standard transfer, with its cost and arrival time, and says that no instant transfer is on offer.
- Fixed: waiting on the report's page for 3 minutes said the client had gone silent and might be sending the report. It was only waiting for you.

## 1.47.2 - 23 December 2026
- Real-world routes no longer disappear because of one thin day. Each airport is read about once a week, and a reading used to replace the one before it. Routes seen in the last four weeks are now kept, each with the day it was seen. This fills in over the next few weeks.
- Real-world routes also include a route that was only seen flown the other way. The line says so, for example "Flown the other way 3 times on 16 December in the real world".
- Fixed: with Show set to Real-world routes, an empty list said the airport may not have been read yet, even when it had been. It now gives the real reason: nothing is recorded from there, the recorded routes are not in the airline's schedule, or none of those flights can be offered now.

## 1.47.1 - 23 December 2026
- Fixed: the featured tours on the Tours tab hardly changed from one month to the next; January would have had five of December's six. From January each month gets a properly different set. December's stays as it is.

## 1.47.0 - 23 December 2026
- New, Tours tab: a spotlight. Until 31 January it is on the A350: all five A350 tours are at the top of Featured this month, the quickest to fly first, above the six tours picked for the month.
- Three new A350 tours. A350 Short Hops is five short flights around Europe, for getting to know the aircraft. Born in Toulouse goes from Airbus's home to Paris, Helsinki, Doha and Singapore. Heathrow A350-1000 is out and back from London to Madrid, Dubai and Toronto, and counts only in the A350-1000.
- Tours now say roughly how long they take to fly, and how long the longest flight is, in the list and for each flight of the tour.
- Changed: the Length box on the Tours tab goes by flying time, not by the number of flights. Short is up to 10 hours, medium 10 to 30, long over 30. A350 Long Haul was called short because it has four flights, which take about 50 hours. In some months this changes which tours are featured; December stays as it was.

## 1.46.1 - 23 December 2026
- Fixed: an airframe SimBrief had just added, such as iniBuilds' A350 V2, could be missing from the SimBrief airframe list for a week or more. The list is now checked every day in the background when FSA Companion starts, and again when you press SimBrief airframe on the Flight tab or Change SimBrief airframe in a charter's summary.

## 1.46.0 - 22 December 2026
- New, Logbook tab: All flights (Alt+L). It lists every flight you have flown with the airline, not just the last 20. Choose a year and a month, each with its number of flights, and press Enter on a flight to read its report.
- Fixed: booking a freighter now offers SimBrief's freighter airframes, such as PMDG's 737-800BCF. They were left out unless you limited a charter to 0 passengers, and never offered for a scheduled flight. If a passenger airframe was kept for a freighter because of that, you are asked again. Thanks to Andreas for reporting it.
- Fixed: for a freighter, the room for packages and the cargo limit are worked out from the freighter airframe's weights with no passengers. Before, packages used the type's passenger airframe, and when the aircraft's page could not be read, the seats of a passenger aircraft of the same type.

## 1.45.2 - 19 December 2026
- Fixed: a SimBrief plan for later today was treated as a plan for the wrong date when its departure was more than 12 hours away. A plan for 23:00 made in the morning got "generate a new SimBrief plan for when you are flying" in the Ready list, and Plan in SimBrief moved its departure to 30 minutes from now. A plan departing up to a day ahead now counts as it is, and Plan in SimBrief keeps its time and date. A departure more than 12 hours ago still asks for a new plan.
- Briefing room: Leaving now has every hour up to 24 hours, not just 3, 4, 6, 12 and 24. When your latest SimBrief plan for the flight departs later than now, its exact time is in the list and the box starts on it. Thanks to Andreas for reporting it.

## 1.45.1 - 18 December 2026
- Fixed: the maximum landing weight could be badly wrong, for example an A380's as 12,292 kg, so the Ready list said a normal plan landed hundreds of tonnes overweight. FSA Companion read the figure off the FS Airlines client's Flying page with text recognition, which misread it, and then kept the wrong figure for every later flight in that type. It now takes FS Airlines' maximum from the aircraft type page on its website, which is exact. The screen figure is used only when the website cannot be read and it agrees with your SimBrief airframe's. The wrongly kept figures are deleted, so nothing needs doing. Thanks to Andreas for reporting it.

## 1.45.0 - 18 December 2026
- New, Fleet tab: Place on hold. It puts the selected aircraft on hold, as the website's own Place on hold does, so nobody can book it. On an aircraft that is on hold the button is Take off hold, which frees it again at once and costs nothing. Both ask first. Only for accounts that manage aircraft.
- Booking or chartering an aircraft that is on hold from the Fleet tab now asks whether to take it off hold. Yes frees it and carries on with the booking.
- The Fleet tab says "on hold" for a held aircraft, which FS Airlines keeps apart from mothballed.

## 1.44.3 - 15 December 2026
- The flight debrief now calls a landing hard or very hard by FS Airlines' own lines: hard above 600 feet per minute, where FS Airlines gives its hard landing penalty, and very hard above 1,500, where it gives its very hard one. Up to 600 is now firm. Before, anything above 600 was very hard and 451 to 600 was hard, so a landing FS Airlines did not penalise could be called hard. BVI's limit for not submitting a flight stays at 800.

## 1.44.2 - 15 December 2026
- Fixed: the Airline tab stopped partway through loading for a pilot who had flown two weeks or more in a row and had already flown this week. Your place, the totals, the standings, the bank, the challenges and the pilot list stayed empty, whichever period you picked. It now loads in full, and Your place says "You have flown 3 weeks in a row, including this week." Thanks to Andreas for finding the cause.

## 1.44.1 - 14 December 2026
- Fixed: FS Airlines replaced its website on 13 December, and the page FSA Companion read the booked flights from is gone. The Live flights tab showed no booked flights, and no flight phases for other pilots. The booked flights now come from the airline's pilot list and each pilot's profile, and the phases from the new website's own flight map.
- The booked flights now need your FS Airlines sign-in, because FS Airlines no longer lists them publicly. Without one, the list says so.
- The scheduled times in a live flight's details now come from the airline's own schedule, because the new website does not give them. A charter has none.
- The bank on the Airline tab now says why when it cannot be read. Before, the whole part disappeared, whether FS Airlines does not show the airline's finances to your account or the website did not answer.

## 1.44.0 - 13 December 2026
- New: dispatch warns of a bumpy ride even when there is no official warning. Wind that changes quickly with height often means turbulence, and your SimBrief plan has the wind at several heights over every waypoint. About 20 minutes before a stretch where it changes by 6 knots or more per 1,000 feet, a message from dispatch says where it starts and ends, how long it lasts, and which level looks smoother, with the time and fuel compared with your plan. For example: "Dispatch advises: descend to flight level 290 before it, which looks smoother, at about 4 knots per 1,000 feet."
- From 9 knots per 1,000 feet it says the ride may get rough. When no level within 4,000 feet looks clearly smoother, or the stretch is under 15 minutes, dispatch advises the seat belt signs.
- It is told once for each stretch, and not where an official turbulence warning already covers where it starts. It is an estimate from your plan's winds, not a turbulence forecast.
- When an official turbulence warning is too deep to get clear of, dispatch names the level inside it that looks smoother, if there is one.
- The time-saving advice says when another level may be smoother or bumpier than your plan's.

## 1.43.0 - 13 December 2026
- New: advice from dispatch when you are running late in cruise. From 10 minutes late, the schedule report and the schedule updates say what dispatch advises, first, and then the other choices: staying at your level instead of a planned climb, another level, a higher speed or a direct routing, each with about how many minutes it saves and what it does to your fuel. For example: "Dispatch advises: stay at flight level 310 for the rest of the cruise. It saves about 4 minutes, for about the same fuel."
- Up to 15 minutes late still counts as on time, so dispatch advises the choice that gets you back within that for the least fuel. When you are already within it, it says no change is needed.
- If the advice changes later in the cruise, it comes as a message of its own, "Message from dispatch". It keeps to your setting for schedule updates, and does not come when those are off.
- A step climb message says when you are late and the climb would cost you time, and that dispatch advises staying level.
- Turbulence and icing: a warning now comes with dispatch's advice, such as the level that keeps clear of it, and about 20 minutes before you reach it a message from dispatch says it again. If the only clear level is more than 4,000 feet away, dispatch advises the seat belt signs (or anti-ice), and names the level in case the ride gets bad.
- The times come from the winds your SimBrief plan has for each height, and the levels are only those SimBrief worked out for your aircraft. Dispatch never advises using more than half of your spare fuel, and never a level that takes you into a warning your plan keeps clear of. No new requests are made to any service.
- Fixed: some NOTAMs came out with no text, only "Until 21 January 00:00 UTC", when the notice opened with a reference to the airport's published pages. They are read in full now.

## 1.42.2 - 11 December 2026
- A VATSIM event at your arrival is now measured as well as named. The briefing counts the aircraft already flying there or filed to that are due during the event, says the count and the busiest hour, and calls the event large (18 or more arrivals in its busiest hour) or very large (42 or more) when the count says so, whatever its name. The count only ever makes an event bigger, since more pilots file as it nears.
- An event organised in the United States that starts on a Friday evening there (22:00 UTC Friday to 02:00 UTC Saturday) and lasts three hours or more is treated as a large event, whatever it is called: that is the Friday Night Ops slot. This works days ahead, before anyone has filed.
- The briefing's own words for event sizes are now "a VATSIM event", "a large VATSIM event" and "a very large VATSIM event".

## 1.42.1 - 11 December 2026
- Fixed: at an airport with a separate departure and arrival ATIS, the briefing room could read the departure ATIS's runways as landing runways and offer no departure runway at all (Atlanta: "landing 26 right, 27 left, 28, 26 left, 27 right"). Each ATIS now speaks only for its own side, and the FAA's wordings "DEPG RWYS, 26L, 27R" and "VIS 26R, VIS 27L, VIS 28" are read.
- Where two parallel runways are in use for departures, the briefing picks the one on the side of the airport your route turns to, as controllers mostly do, and says so. Ground may still assign the other. A runway too short for your aircraft type is never picked.
- For a landing more than two and a half hours ahead, the briefing now counts the aircraft on VATSIM already flying or filed that are due at your destination within half an hour of your landing. If that alone is moderate traffic or more, it says so and counts it for extra fuel; a long-haul event shows up this way hours before you land.

## 1.42.0 - 11 December 2026
- The briefing room now reads the runways in use from an ATIS, for a departure or landing within the next 90 minutes. For the departure it suggests planning that runway in SimBrief, so its take-off figures are for the right runway: a tick box such as "Plan runway 31 left for departure at Kennedy", saying where it comes from. Unticked, SimBrief picks the runway itself. The arrival runway is left to SimBrief; the briefing tells you the landing runways in use and says when none of them has an ILS.
- Before you book: if the runway you would land on has no ILS, you get a note and are asked whether to continue with the flight. It goes by the runways in use now when you would land within 90 minutes, and otherwise by the wind forecast for your landing time. It also says which runways there do have an ILS.
- Where the ATIS comes from, in this order: SayIntentions' ATIS when SayIntentions is running, VATSIM's ATIS when Flying on VATSIM is ticked, then the airport's own real-world ATIS (atis.info in the United States, atis.guru elsewhere). A real-world ATIS older than an hour is not used. Where no ATIS names a runway, nothing is suggested.

## 1.41.0 - 11 December 2026
- New: the briefing room. Before SimBrief opens, FSA Companion looks at the flight ahead and tells you what it found: a verdict (Good to go, Go with things to know, or Think twice), then the departure, the arrival at your landing time, the way there, and how the extra fuel was worked out. It opens after you book a flight and from Plan in SimBrief; a new Briefing room button on the Flight tab opens it at any time. Nothing is spoken when it opens: Tab moves from part to part.
- The arrival weather is the forecast for the time you land, not the weather now, with the likely runway, its crosswind and whether it has an ILS. Low visibility and low cloud are told but never weighed and never add fuel.
- Leaving says when you mean to go: in 15, 30, 45 minutes, 1 hour, 75, 90 and so on (30 minutes to start with). Change it and the whole briefing is worked out again for the new landing time. If leaving later would avoid the weather or an event, the briefing says so.
- Extra fuel: the airline's dispatchers suggest extra fuel only when something calls for it (thunderstorms, snow, freezing rain, a crosswind near the limit, wind shear, a VATSIM event or busy traffic at your landing time, storms across the route), and say why. Each choice in the Extra fuel box gives the minutes, the weight and what it costs the airline to buy. If you take what dispatch suggests, or up to 10 minutes more, it is signed off by BVI dispatch. Take more, or less, and dispatch asks whether you are sure before SimBrief opens.
- Flying on VATSIM: asked the first time, then a tick box in the briefing room. Ticked, the briefing checks VATSIM events at your departure, arrival and along the route at the times you are there, how many arrivals are due when you land, the queue at the departure, and controllers online and booked. For a long flight the arrival traffic cannot be counted yet, so the briefing says whether an event is listed for your landing time and how big it is. Unticked, VATSIM is not read or mentioned.
- Winds on the way: the average headwind or tailwind at a likely cruise level and what it does to the flight time, from the wind forecast along the straight line between the airports.
- When the destination gives a reason to choose the alternate with care, the briefing suggests one whose forecast for your landing time is good, and says why it is suggested.
- Plan in SimBrief from the briefing room fills in what you chose: the extra fuel as minutes, extra taxi fuel, the alternate, your departure time, and a dispatcher remark saying whether dispatch signed the fuel off.
- After SimBrief, the ready list says whether the extra fuel the plan carries is signed off by dispatch, and whether the wind forecast on the plan's own route now differs from what the plan used.
- In flight on VATSIM, about two hours before landing, an Arrival traffic check message arrives if the traffic or an event at your landing time calls for holding fuel, with whether your plan's extra fuel covers it.
- Settings, General: "Open the briefing room before SimBrief" turns it off; Plan in SimBrief then opens SimBrief directly as before.

## 1.40.8 - 11 December 2026
- The debrief's Landing section always gives the feet: how many feet left or right of the centreline you touched down, even when you were as good as on it.
- Bounces are counted, with about how high the highest was, for example "You bounced twice, the highest about 6 feet." The recording is once a second, so a very short hop can be missed and the height is approximate.
- A new line says how well you held the centreline from touchdown down to 60 knots: your average distance from it, the furthest you got and on which side, and a word for it (well held, fair, or it wandered). It replaces the old "On the rollout you drifted" line, which only appeared when you were more than 25 feet off.

## 1.40.7 - 10 December 2026
- Show real-world routes now reads the airline's aircraft again after your flight report goes up, and whenever its copy is more than 10 minutes old. It kept the copy it read during your flight, so at the airport you had just landed at it said no aircraft was free, though the one you flew was.

## 1.40.6 - 10 December 2026
- The arrival report now waits until you are on blocks: parked, parking brake set and every engine shut down. FS Airlines says "On blocks" whenever you stop with the parking brake set after landing, a hold on the taxiway included, so the report and its "On blocks" announcement used to come while you were still taxiing. If the flight report goes up before the engines are shut down, the arrival report goes with it, as before.
- The fuel differences in the ACARS reports now add up: each is the two figures you hear, subtracted, in your weight unit. In pounds, "12,809 pounds, plan 13,014 pounds" was followed by "220 pounds less" because the difference was worked out in kilograms.

## 1.40.5 - 10 December 2026
- SNOWTAMs in the NOTAM messages are now read in plain English, runway by runway: what is on the runway, how good the braking is, and its condition code, for example "Runway 09: wet along its whole length, braking good (condition code 5)". Where the runway differs along its length, each third is read. Remarks after it, such as "Runway 09 chemically treated", follow in words.
- Other NOTAMs read more naturally: "due to" becomes "because of", a navaid's name reads as "locator EMW (East Midlands)", and more abbreviations are written out (apron, touchdown zone, stopway, holding, radial and others).

## 1.40.4 - 9 December 2026
- The training fleet's aircraft now fly training flights only, everywhere: they are no longer offered when you book any other flight, in the charter aircraft list, in Aircraft that can fly there, or to be moved to an airport for a flight. If they are the only aircraft at the airport, you hear that they fly training flights only. Training flights are still flown only in training aircraft, as before.

## 1.40.3 - 9 December 2026
- Flight suggestions and Find a flight's real-world routes never offer an aircraft of the training fleet any more. Those aircraft are kept for new pilots' training flights; an A320 of the training fleet at Heathrow used to come up for Heathrow to Munich. Training flights are unchanged.

## 1.40.2 - 8 December 2026
- Flight suggestions never offer a light aircraft any more: the general aviation fleet, and types such as a Cessna, Mooney or TBM wherever they are. A TBM parked for years used to come up as a "Lonely aircraft". Rosters already left them out. Training flights are unchanged.

## 1.40.1 - 8 December 2026
- Find a flight, real-world routes: with an airport in To and From left empty, real flights arriving there now (landing, taxiing in or just on the stand) come first, with callsign, airline, type and where they came from. Each line is that route from the airport the flight came from, and is listed only when one of the airline's aircraft there can fly it.
- The box beside Show real-world routes now says "Leaving or arriving now only".

## 1.40.0 - 8 December 2026
- Find a flight: new **Show real-world routes** tick box (Alt+W). The list shows routes real airlines fly, narrowed by From, To and the other filters, and only those with one of the airline's aircraft at the departure that can fly them. Routes in the schedule book as usual; routes not in it say "Not in the schedule", and you add them to the schedule or book a charter.
- With an airport in From, real flights leaving there now (at the stand, taxiing or just airborne) come first, with callsign, airline, type and destination.
- A box beside it narrows the list: leaving now, in the schedule, or not in it. To and Country offer only what the list has.
- The aircraft named for a real-world route is the closest match: same type, then family, then size. Flight suggestions' real-world list uses the same rule, so a turboprop route no longer picks an MD-11.
- An aircraft too big for the destination's runway comes after every one that fits, and if it is the only one there the line says the runway is short for it. Where no real type is known for a route, its length decides the size (a short hop gets a narrow-body, a long-haul a wide-body).
- Find a flight: when the real-world list is empty, it says why: the airport has no real-world routes yet, the airline has no free aircraft there, or none that can fly them.
- Fleet: the Location box takes a typed airport code (Enter says how many aircraft are there, or none). Typing a code with no aircraft used to jump to an unrelated airport.
- Book a charter uses the line you are on in the list, and the aircraft step starts on the aircraft the line named.

## 1.39.10 - 8 December 2026
- Fleet tab: typing an aircraft type's ICAO code in the Type box lands on that type, for example b738 for the Boeing 737-800, even where another type's name starts with the same letters.
- Fleet tab: Location now lists only the airports where the aircraft left by Fleet, Type and Condition are parked, with how many are there ("EGLL, 3 aircraft"). Choose a type and you get just the airports that have one. At my airport is offered only when one is at yours.

## 1.39.9 - 8 December 2026
- Plan in SimBrief: a departure time that is already past, or less than 30 minutes away, becomes 30 minutes from now, so you have time to set up. FS Airlines gives a charter the minute it was booked as its departure, and a plan made straight after booking said "planned off blocks 5 minutes ago". A departure planned for later the same day is kept.
- Packages tab: a Find box (Alt+D) narrows the destinations as you type an airport code or a city, and the list can be sorted by airport code or by city.
- Aircraft that can fly there: the Sort button is now a Sort combo box, and it re-orders the list without closing the window. The main button reads Fly this aircraft on an aircraft at the airport you are already at.

## 1.39.8 - 8 December 2026
- After a flight, the competition news no longer asks FS Airlines for your whole flight history again. Your new flight is taken from the airline's logbook, which the app has just read, so there is one request fewer for every flight and the news can no longer miss a report that FS Airlines had not listed yet.

## 1.39.7 - 8 December 2026
- Challenges: a challenge you had just completed could say it was not done for up to a day, while the same page said "Completed in the airline by" with your name. Straight after a report was filed the app read your flights again, sometimes before FS Airlines had listed the new one, and kept that answer. Your filed flight is now added from the airline's logbook, with no extra request. If one still shows as not done, press Refresh on the Challenges page.

## 1.39.6 - 8 December 2026
- Upset pause: a steep bank or pitch must now be held for 5 seconds, not 2, before the simulator is paused, after a pilot in a steady cruise was paused on two readings of 50 degrees of bank that he never saw. The log now keeps the last 30 seconds of bank, speed and altitude before a pause.
- Upset pause: when FSA Companion pauses the simulator, a Simulator paused window now opens with a Resume simulator button, and the same button is on the Flight tab. The Escape key in the simulator does not release this pause, and a pilot was left not knowing how to carry on. The spoken message now says where the button is.

## 1.39.5 - 8 December 2026
- Standings: a flight that FS Airlines filed with far too many hours after a long pause (10 hours 43 minutes filed as 16 hours) is now corrected for every pilot, not only on the computer of the pilot who flew it. The corrections are a short list the airline keeps; this week's long flight is on it.

## 1.39.4 - 8 December 2026
- Share flight now opens a window saying the link is copied to the clipboard, with the link and a button to open the page.
- The shared flight page shows a photo of the aircraft type, and its route line is easier to see.

## 1.39.2 - 8 December 2026
- Light aircraft are no longer offered for flights they could not sensibly make: a Mooney, a Baron or a TBM was listed for a flight of 1,150 nautical miles. Their ranges are now what they fly with people aboard and reserves.
- A charter booked after choosing an aircraft in Aircraft that can fly there (or for a mission) now starts on an aircraft of that type, not on the one you chartered last time.

## 1.39.1 - 8 December 2026
- Create roster: the aircraft at other airports are now listed nearest you first, each with how far away it is, instead of by airport name.

## 1.39.0 - 8 December 2026
- Today's missions, in Flight suggestions under Show: flights worth flying today because of something really happening in the world (a big match, a summit, a launch, relief after a storm), written each day from public news and earthquake reports. Enter on one takes you through the usual steps: the flights or a charter, your move, the aircraft, the booking. A mission with no set departure starts with the aircraft that can fly there. FSA Companion names the day's missions once a day.
- The usual list in Flight suggestions is now called Regular suggestions.
- The list of aircraft that can fly to an airport has a Sort button: nearest you first, or nearest the destination first.
- Share flight, on the Flight tab while flying: a link to a web page that shows your flight live to whoever you send it to, in words for screen readers and on a moving map that zooms in to the airport for the landing and the taxi. It shows only the flight you are sharing, never your name, and ends with the flight.
- The debrief says when your flying has really changed: landings getting softer or firmer, ratings improving or slipping, over your last five flights against the five before. Said once, not every flight.
- Plan a journey, on the Roster page: type where you want to end up and it lists the scheduled flights that get you there, one connecting to the next, and books the first.

## 1.38.2 - 8 December 2026
- Flights to and from Samarkand (UTSS in the schedule, UZSS in the simulator) and Palm Beach (KPBI in the schedule, KDJT in the simulator) now have their airport name, distance and flight time.

## 1.38.1 - 8 December 2026
- Find a flight: your recent SimBrief plan's destination is still filled in when FS Airlines had not yet said where you are the first time the page loaded.

## 1.38.0 - 8 December 2026
- Fly to an airport and Airline schedule are now one page, Find a flight. From and To are boxes you can choose from or type an ICAO code in; with the filters (country, length, days, only flights I can book now) the list shows the scheduled flights that match. Book a charter and Aircraft that can fly there are buttons beside the list, and use the airports in From and To. How do you want to book now has five choices.
- Typed codes take effect on Enter or when you move on, and Enter says what was found. With no flight, the list has one line saying so and what you can do: a charter, or (for managers) adding the flight. A code that is not an airport is named.
- A destination typed in To is kept when you change From.
- Aircraft that can fly there lists the aircraft nearest the airport in From first (with From on My airport or Any airport, nearest you).

## 1.37.0 - 8 December 2026
- Charter is no longer a separate choice under How do you want to book. A charter is booked from Fly to an airport (Find flights, then Book a charter instead), and from Charter there and Charter with this aircraft, always through the same steps: aircraft, limits, SimBrief airframe, summary, packages, SimBrief. The passenger and cargo limits are now their own step; press Enter there for no limit.
- Fly to an airport: the Find flights button is now Find flights or charter, so a charter is easy to find.
- Where to fly next is now called Flight suggestions.
- SimBrief airframe: when you book an aircraft you have flown before, the airframe you used with it last time is used without asking, and the booking says which. To change it, press Change SimBrief airframe in a charter's summary, or the new SimBrief airframe button on the Flight tab once the flight is booked. An aircraft you have not flown before still asks.
- Fleet tab, Charter with this aircraft: a destination already typed in Fly to an airport is used; otherwise you are asked for it.

## 1.36.2 - 8 December 2026
- Airline schedule: changing From, To or another filter no longer lags. Listing the whole schedule took over a second each time, and longer the first time while the airports were named one by one; it is now about ten times quicker.

## 1.36.1 - 8 December 2026
- Airline schedule: with From on Any airport (or an airport you are not at), the whole schedule is now listed, so To has every destination. It used to list only the flights from your own airport while Only flights I can book now was ticked.
- Kuwait International is known under its old code OKBK, which FS Airlines' schedule still uses, so flights there have a name, a distance and a believable flight time (Los Angeles to Kuwait read "flight time 50 minutes").

## 1.36.0 - 8 December 2026
- The check at Fly! now compares the simulator's zero fuel weight with your SimBrief plan for the booking, not with FS Airlines' figure for its generic aircraft. Loaded to the plan, nothing is said.
- The maximum landing weight is now always on the Ready list before Fly!, with what your SimBrief plan lands at, and FS Airlines' maximum is known from the first flight in a type (from its aircraft page).
- Booking has a new step, SimBrief airframe: choose the airframe you fly the aircraft with, from every airframe SimBrief lists for the type. It starts on your last choice for that aircraft, or a best guess, so Enter keeps it. Plan in SimBrief then uses that airframe, so SimBrief keeps the booked load.
- The chosen airframe's maximum zero fuel weight is now the limit for the load. FS Airlines' generic aircraft is often lighter and stronger than an add-on (its A320 carries about 4,100 kg more than the Fenix), so: packages stop at what the airframe can carry, a charter gets a cargo limit from the airframe, and for a scheduled flight you are told with the booking when FS Airlines can load more than the airframe carries, and Plan in SimBrief leaves off the freight that does not fit and says how much.
- Fly to an airport has a new button, Aircraft that can fly there: type a destination and it lists the airline's free aircraft with the range to fly there, each with its type, where it is parked, the distance, how many are free and how far it is from you. Fly from there carries on with the booking from that airport. Clearing From and pressing Find flights does the same.
- Charter: the read-only box with the destination airport's name is gone. The booking summary still names the airport.

## 1.35.0 - 8 December 2026
- After FSA Companion exits the FS Airlines client because a flight must not be submitted (a landing harder than 800 feet per minute, a crash, a wrong airport and the other serious penalties), it now finishes the job: it starts the client again, presses Delete Flight if the client has saved the aborted flight, and tells you the booking is back in the hangar to fly again.
- The exit is now immediate for every one of these, not only a crash: FSA Companion no longer waits for you to slow down, because the client has been known to submit a report by itself. Only the FS Airlines client closes; keep flying the aircraft.
- Such a flight cannot be carried on: Continue Flight refuses with the reason and is greyed out in the client's own window. If the flight is under way again all the same, the client is exited again.
- While a flight must not be submitted, End flight is now greyed out in the client's own window too, not only refused in FSA Companion. If a report is uploaded anyway, you are told to let the airline's staff know.
- For BVI virtual the two never-submit rules are always on, at 800 feet per minute. They can no longer be switched off or changed in Settings; the tick boxes show only for another airline.

## 1.34.0 - 8 December 2026
- Booking now starts on a new choice, Fly to an airport, which replaces My SimBrief plan. Type where you want to go (From starts on the airport you are at) and press Find flights or Enter. One list answers it whatever the airline flies: the scheduled flights between the two airports, a charter, or a new schedule route for managers. Then the steps are always in the same order: your move if needed, the aircraft, the packages to load (before the booking, as always), the booking, and last "Plan it in SimBrief now?", so the plan has the booked passengers, cargo and packages.
- My tours is a new booking choice on the Flight tab: the tours you have joined, each with its next leg. Enter flies the next leg, with the same steps. Finding, joining and following tours stay on the Tours tab.
- My SimBrief plan is gone as a way to book, because a plan made before booking rarely had FS Airlines' weights and had to be made again. A plan you already made is still used: when your latest plan leaves from where you are, its destination is filled in for you; its aircraft type starts the aircraft list; a charter takes its loads as limits (a plan from the last 12 hours); a new schedule route takes its times and route; and its route is kept in the plan made after booking.
- A scheduled flight booked with Fly to an airport has its route and times in the airline schedule updated from your SimBrief plan once the plan is read, as booking from a plan did before (managers only; the setting on the General tab is unchanged).

## 1.33.1 - 7 December 2026
- Your time in the air on the Airline tab, in the standings and in the start-up message now comes from FSA Companion's own flight clock, from off blocks to on blocks, for your own flights. FS Airlines works its time out from the simulator's clock, which can jump during a long pause: a 10 hour 43 minute flight was filed as 16 hours 6. The FS Airlines website and other pilots' times are unchanged.
- Early or late is still judged against your SimBrief plan. A pause in the air is not counted, and when it lasted 5 minutes or more the arrival says so: "On blocks 10 minutes late, not counting 2 hours 5 minutes paused." If you do not pause, the schedule checks work exactly as before.

## 1.33.0 - 7 December 2026
- The delay reason you give in ACARS is now written into your FS Airlines report comment ("Delay (FSA Companion): about 25 minutes late. Reason: Weather."), so the airline sees it with the report. The question now also comes at touchdown when you land more than 15 minutes late, so the answer still reaches the report; it is asked only past 15 minutes, and not when the SimBrief plan was plainly made for another time of day.
- Quiet on the approach: below 5,000 feet above the ground on the way down, news that can wait (other pilots' flights and reports, airline and competition news, schedule updates) is held and said in one go after the landing roll or a go-around. Penalty warnings, stands, the client's questions and the touchdown are spoken as always. Settings, FS Airlines tab: off, 3,000, 5,000 or 10,000 feet.
- Long pick lists (8 lines or more: aircraft, flights, destinations) have a Find box. The list still opens with focus on it; Shift+Tab or Alt+F reaches the box, type to narrow, Down arrow goes back to the list, Escape clears it.
- Booking questions say where you are in the chain: their titles start "Step 3: Aircraft for BVI123".
- NVDA users: announcements now also show in braille.
- Report comment: your own words before and after the app's lines are kept, the box is not rewritten while you are typing in it, it is kept up while the simulator is paused, and the last flight's lines never go into the next flight's comment.
- Stands: a stand is never called free when VATSIM or VATSIM UK could not be read; a VATSIM UK assigned stand with someone parked on it is not taken, and you are told why; you are told when your departure stand is taken and nothing else fits; a failed recheck is tried again; a parked aircraft of unknown type is treated as a wide-body.
- Flight tracking: restarting FSA Companion no longer invents a flight from old log lines; penalty timers do not run through a pause; cruise and descent survive a restart; a flight joined in the air still records its landing; the stall-warning pause needs two readings in a row; the simulator link retries after a failed start.
- Debrief and competition: a route record you did not win no longer goes into Share my flight; a landing that was not recorded is not scored or called butter; "best week ever" is said once; flights past midnight no longer win route records by mistake; "behind" gaps no longer read 3 minutes too long; training routes are not suggested once training is done.
- FS Airlines website and API: a rate-limit answer is respected for 30 minutes and failed calls answer from the kept copy instead of asking again; a route insert that got no answer says it may have been added; the updater refuses a download it cannot check; live flight times across a month end sort correctly.
- Windows and keys: the update offer waits for open dialogs; starting FSA Companion twice brings the open dialog forward; sentences that a dialog used to cut off are now in the dialog; tab order in flight follows the screen; a settings error moves to the right tab; the VATSIM events and Fleet lists keep your place; the status hotkey always says something.

## 1.32.0 - 7 December 2026
- Upset pause: if the aircraft upsets 10,000 feet or more above the ground, FSA Companion pauses the simulator and says why, so if you have stepped away you come back to an aircraft you can still recover. It pauses for a steep bank or pitch held for 2 seconds, a dive faster than 8,000 feet a minute, the stall warning, or the wings rocking while the speed bleeds away; turns, turbulence bumps, emergency descents and slowing down are never paused. It pauses once; after you unpause it waits for a calm minute before it can pause again. On by default; turn it off on the FS Airlines tab of Settings.
- The landing data suggests an autobrake setting: the lowest that stops with a 15 percent margin, with its estimated landing distance and how much runway it leaves. SimBrief's plan only gives the distance with maximum manual braking, so this is an estimate worked out from it.
- A pause in the air no longer counts against your schedule, even when the simulator's own clock keeps running through it (it could make a flight hours "late").

## 1.31.1 - 7 December 2026
- Taxi flight data checks eased to where airlines' monitoring actually flags: a turn now counts above 20 knots (it was 15) and only a real turn, not a gentle curve, and taxi speed above 30 knots has to last 20 seconds (it was 10).
- With the simulator paused in the air, the schedule updates stop instead of saying "30 minutes more behind schedule" every half hour (they timed the rest of the flight by the frozen ground speed), and the flight data checks ignore the frozen attitude. Both carry on once the aircraft moves again.

## 1.31.0 - 7 December 2026
- Flight data monitoring, as real airlines do it: an ACARS message when your flying goes past a limit an airline would flag (bank over 35 degrees, or less near the ground; pitch over 20 degrees up or 10 down; over 1.8 g or under 0.5 g; descending faster than 1,000 feet per minute below 1,000 feet; the gear up below 500 feet on the way down; taxiing faster than 30 knots, or faster than 15 knots in a sharp turn). Each has to last a few seconds, so a bump never counts. The flight's events are written automatically into the client's report comment, after your own words, so the airline sees them with the report.

## 1.30.3 - 7 December 2026
- Expected landing and on-blocks times (In flight list, Timings, schedule reports) now come from your SimBrief plan's own times for the rest of the route, corrected by how your flight is keeping pace with the plan, instead of the straight-line distance at the present ground speed. That figure ignored the winds ahead and the route's real length, and in the climb it read 40 minutes late on a flight that was early.
- ACARS airborne report: with a SimBrief plan it now says where the fuel stands against the plan: take-off fuel against the plan's, taxi fuel used against the plan's, and the landing fuel that gives if the trip burns as planned.
- The ACARS airborne report is now announced from 10,000 feet (or at cruise, or 15 minutes after take-off), not at 2,500 feet: nothing in it is needed in the climb. Other messages are announced as before.
- Plan in SimBrief now always asks for the detailed navlog: SimBrief's dispatch page had it switched off for links from FS Airlines, and the expected landing time, fuel checks and position reports read it.
- Add to schedule: the window now has the website's load limits, Limit passengers to and Limit cargo to (kg). FS Airlines then books no more than that on the flight, for every pilot who books it. Unticked, as before, means no limit.
- The booked flight's cargo is now read "cargo X, packages included": the booking's figure already counts the packages on board, which are listed next, so they could be loaded twice.
- Flight report window: cargo and package income are no longer read as "Cargo: 1003"; income, costs, ticket prices, passengers by class, packages and the fuel at each stage are read with their units, and raw fields such as "Ts" are left out.
- Repairs: an airline in debt is now said to be in debt, not to have money.
- Aircraft type weights from the FS Airlines website are read in the unit the page prints.
- Add to schedule: a limit of 0 is refused (untick for no limit), and the route is not added if FS Airlines did not take a limit.
- Charters: a refusal mentioning a booked flight is no longer announced as "Charter booked", and a refused destination is no longer offered as a confirmation.
- Editing a route keeps its passenger or cargo limit.
- After booking or cancelling, the Fleet tab no longer shows the aircraft's old booked state.
- A website outage no longer leaves "your account cannot add routes" or "cannot repair" for the rest of the session.
- Ready check: the "fly it lighter, FS Airlines pays either way" claim is gone (it was never measured), and "loaded to the maximum" now uses FS Airlines' own maximum zero fuel weight, only when the booking is at it and some load is on board.
- Plan in SimBrief: your weight unit setting wins over a kilogram plan made from FS Airlines' link; a freighter airframe is never named for a passenger booking; an old plan's North Atlantic or Pacific track route is not copied to a new date; and when no airframe of yours is known, it says what to enter.
- The in-flight refuelling warning uses your weight unit.

## 1.30.2 - 7 December 2026
- ACARS: the message is now a read-only text box, so the screen reader can read it by word and by letter as well as by line. Each new message starts at its top; before, the list stayed on the line you had reached in the previous message.

## 1.30.1 - 7 December 2026
- Plan in SimBrief now really fills in the booking's passengers and freight. SimBrief had been leaving both on Auto, because the link named only the aircraft type (A35K) and not your own airframe. It now names the airframe you last planned that type with, or, for a type you have never planned, the one you added from the same maker when there is only one.
- Plan in SimBrief sends the freight in your SimBrief units. FS Airlines' link always said kilograms, which switched a pounds plan to kilograms.
- Ready list: when your plan's passengers or freight differ from the booking, it says what to enter in SimBrief, and a plan with no freight is told apart from its Baggage line, which is only the passengers' bags.

## 1.30.0 - 7 December 2026
- Airline schedule and My SimBrief plan: a new button, Add a new flight to the schedule (for airline managers who may add routes). It adds a flight before you have a SimBrief plan for it. Type the two airports; if the airline already flies them you get those flights to book instead. Otherwise the Add to schedule window opens, filled in, and the flight is booked and offered to SimBrief. Once your plan for it is read, the plan's route and times go into the schedule.
- Booked flight: a new button, Read SimBrief plan again. A plan you generated again after booking can now be read straight away; you hear what was read and whether it matches the booking.

## 1.29.1 - 6 December 2026
- In flight list: a new landing weight line, until you land: the maximum landing weight (FS Airlines' own for the aircraft type once its client has shown it, else the SimBrief airframe's), what the aircraft weighs now and how far over or under the maximum that is, and your SimBrief plan's landing weight. Before, the maximum was only mentioned when something was already wrong.
- Start-up: the welcome says again who leads the airline's standings this week, whoever it is. 1.29.0 had cut it down to congratulating only you.

## 1.29.0 - 6 December 2026
A review of the whole app for messages that tell you nothing, things said twice, and bugs.

Fewer messages that say nothing:
- Gone: "FSA Companion is checking your booking with FS Airlines" after a client reset (nothing ever followed it), "will say when it is tracking again" in the freeze warning, "Starting the FS Airlines client" at every start, "No SimBrief plan for this flight, so there is nothing to compare with" in every timing report, "Times are UTC" (UTC is now part of each time), the Later speech in the roster windows, "It is shown when you bring up FSA Companion" after a crew-centre message, "Reading the repair quote", "Unpacking", and the "Departure stand: checking" line.
- With SayIntentions there is no arrival stand line until it assigns one.
- No NOTAM message when no airport has a notice that matters.
- The oceanic and holding-fuel messages only promise a reminder that will really come.
- The week streak is spoken at start-up only while this week is still to fly, and the 3-month activity reminder comes at most once a day.

Said once, not twice:
- Poor destination weather is not repeated at 80 nm when the report has not changed, and the all-clear when it improves is now spoken.
- Penalties, one refuel, a sim disconnect, the Flight Aborted box, and the airline-policy exit are each said once.
- The SayIntentions stand is not announced again after a failed read of its file or when it renames the same stand, and never wrongly as "changed". The stand's name is said once in each stand message.
- Fuel checks are at least 15 minutes apart.
- Another pilot's landing is left to their report when competition news is on.
- An ATIS is read once when the broadcast already reads as words.

Bugs fixed:
- A website that cannot be reached is no longer reported as a refused username or password (here and in Settings, Test connection).
- The roster moves on after a flight even when the airline's report list has not caught up.
- ACARS no longer stays silent until the next flight after a take-off abort or a sim crash.
- After a diversion, the new airport's ATIS is sent.
- Your own VATSIM UK stand assignment is found despite the VATSIM feed lagging, and never reported as taken by you.
- The bank summary no longer fails on an empty row, a broken real-world routes download no longer stops Where to fly next for 12 hours, and settings and challenge files are written safely.
- Typing a letter in a dropdown copied from the FS Airlines client now changes the client's dropdown too.
- Book charter cannot be started twice by a double press. Opening a report or aircraft details twice does nothing extra.
- "At stand" needs the parking brake set, and clears if you move on. The parking brake reminder comes after a minute stopped and again at the next stop, so it is heard at the stand, not only at the first hold-short.
- The North Atlantic track letter is now read from the route.
- Results are no longer cut off by the focus moving (charter errors, repairs, challenge flights), and the Test connection result in Settings is read.
- Duplicate Alt keys changed: Suggest landing runway Alt+I, Move me to an airport Alt+V, Book charter Alt+C, Fly this one Alt+T.

Wording:
- Durations are spelled out with correct plurals ("1 hour 5 minutes", "flight time about 3 hours 45 minutes"), "in your one flight", no "0 v$", no stray "and" in Wrapped, forecasts ending at 24:00, US visibilities like 1 1/2 miles, landing fuel "on plan", unlabelled client controls, and an unknown FS Airlines answer said in words.

## 1.28.11 - 6 December 2026
- Stand suggestions: with SayIntentions running, there is no longer a message saying your arrival stand will come from SayIntentions and that another message will follow. The only message now is the stand itself, when SayIntentions assigns one. Until then the arrival stand line still says none has been assigned yet.

## 1.28.10 - 6 December 2026
- Flight times: FS Airlines' default timetable slot, 09:30 to 10:20, is no longer taken as a real 50-minute flight unless the flight really is about that short. Routes left on it now show a flight time worked out from the distance. Before, Newcastle to Munich showed 50 minutes instead of about 1 hour 40. The airline's schedule on the website has also been corrected.

## 1.28.9 - 6 December 2026
- Fleet: "Book a flight with this aircraft" and "Charter with this aircraft" now refuse an aircraft that is not free for booking (in maintenance, booked, being sold or being moved) and say why. Before, they could offer to move you, at a cost, to an aircraft FS Airlines would not let you book.

## 1.28.8 - 6 December 2026
- ACARS: the arrival NOTAMs now follow the runway in use. When a runway change message has told you ATC is landing on another runway than your SimBrief plan's, the notices about that runway come first and are marked "Runway in use", instead of those about the planned runway. Before, a flight planned for 09L at Heathrow and told 27L was in use still had the 09L notices put first.

## 1.28.7 - 6 December 2026
- ACARS: the arrival report now always comes. FS Airlines does not always record its on-blocks moment, and without it there was no arrival report, no gate-to-gate fuel and nothing added to your on-time record. The app now takes it from when you stopped with the parking brake set, once the report is filed.
- ACARS: the hotkey reads a package in order of usefulness: the load sheet and takeoff data before the NOTAMs, the landing data before the alternates' weather.
- ACARS: no more ATIS updates after touchdown. A departure weather the weather service did not give is asked for again, up to three times before take-off.
- Holding: a hold is no longer dropped by one dip below 2,500 feet above the ground or below 120 knots, which lost the fuel warnings for a quarter of an hour. The fuel warnings are not spoken once you have flown away from the hold. With no alternate fuel in the plan, the warnings no longer speak of an alternate.
- Step climb: a descent and climb back in cruise no longer stops later step climb messages. A message that comes after the waypoint says it is behind you and to climb now.
- Charter with packages: the cargo limit covers the packages loaded when booking, and the app says what is left for FS Airlines' own cargo. If the charter is then not booked, you are told the packages are still on the aircraft.
- Lists of choices: pressing the same letter again steps through every choice that starts with it, as before 1.28.1; typing different letters still searches.
- Landing: the landing rate line is recognised however the screen read spells it, never taken for a penalty, and its figure is read correctly.
- Tours joined before 1.28 now say which airports are hard approaches. Aircraft's story uses the logbook already kept and spends no FS Airlines call. The Packages tab no longer stays on "Loading" after an offer with nothing to load.
- The log now records every line the app speaks, so a wrong announcement can be traced.

## 1.28.6 - 5 December 2026
- Landing: the app no longer announces your touchdown rate as a penalty. FS Airlines lists the landing rate under its penalties and events on every landing, and when the screen read of that line came out slightly wrong the app spoke it as "FS Airlines penalty", even after a gentle landing. It is a record, not a penalty, and costs nothing. A real hard landing is still announced.
- The log now records the exact words of each penalty read from the FS Airlines window, so a wrong announcement can be traced.

## 1.28.5 - 5 December 2026
- Packages before booking: the room is now worked out from the seats the aircraft has today, read from its own page, so a change of seat layout is picked up at once. The airline's flight log, which remembers the most an aircraft ever carried, is used only when the page cannot be read.

## 1.28.4 - 5 December 2026
- Booking: packages are now offered before the flight is booked. Once you have chosen the aircraft for a scheduled flight or a charter, the app offers the best packages to the destination that fit, loads them if you say yes, and then books. FS Airlines fills only what room is left with its own cargo. Booked the other way round, that cargo took the room and no package fitted. Packages pay several times more per kilogram than FS Airlines' own cargo.
- The load is kept within the maximum zero fuel weight with a full cabin. When your SimBrief plan is for the same aircraft type and route, the packages never weigh more than the plan's cargo, so the booking still matches the plan. On a charter with a cargo limit, the packages come off that limit.
- Nothing is asked when there are no packages to the destination, when none fit, or on a training flight.

## 1.28.3 - 5 December 2026
- Charter: once an aircraft is chosen, the cargo limit box shows the most that aircraft type can take, so when you tick the limit you start at the top and step down. The box's name says the maximum too. A limit you already ticked, or one filled in from your SimBrief plan, is left alone.
- Charter: the cargo limit is now labelled as FS Airlines' own cargo, with packages separate, so it is clear that a lower limit leaves room for packages.

## 1.28.2 - 5 December 2026
- Ready check: when the simulator aircraft is lighter than the booking, the warning now says you can fly it lighter and that FS Airlines pays for the booked load either way. When FS Airlines loaded the booking to the aircraft's maximum zero fuel weight, it says so, because a plan with less room has to leave some of the load behind.
- Packages: when nothing fits under the maximum zero fuel weight, the message now says how little room is left and why (the booking's own passengers and cargo), and on a charter that booking it with less cargo leaves room for packages. It no longer ends with a sentence meant for a load that goes ahead.

## 1.28.1 - 5 December 2026
- Typing in any list of choices in the main window jumps to the match and remembers your letters for two seconds: type lp to reach the first airport starting LP, or the whole code, lppt, to land on LPPT. Works in Location on the Fleet tab, From and To when booking, and the other filters.
- Fleet: the Search box also finds an airport code or an aircraft type, so typing EGLL shows only the aircraft parked at EGLL.

## 1.28.0 - 5 December 2026
- ACARS: a Step climb message about 40 miles before your plan climbs to a higher cruise level, with the level. Only real step climbs: higher than the flight has been so far and then held for at least 20 minutes. SimBrief's descend-and-climb-back levels at boundaries are ignored, and nothing is sent when you are already at the new level, for example because ATC climbed you early.
- ACARS: holding patterns are detected (early in the second lap). A Holding fuel message gives the least fuel to leave the hold with (destination, alternate and final reserve), how much you can burn before that in weight and in minutes, and the weather at the destination and your alternates. You are told aloud at 5 minutes left and at the minimum. The landing report gives your holding time.
- Debrief: the wind at touchdown on your landing runway (crosswind and its side, headwind or tailwind), praise for a good landing in a crosswind of 10 knots or more, and a count of go-arounds before the landing.
- New landing record, kept on this computer: your strongest crosswind landing and your night landings. A new best appears in Your milestones, and the totals are in My career.
- Where to fly next: weather is now a reason to fly. Challenging weather suggests a destination with strong or gusty wind, a real crosswind, low cloud or reduced visibility that is still flyable (never an airport with poor weather), and Calm weather suggests one with clearly good weather and light wind. The Show box has both as choices. It uses the public weather service, none of the FS Airlines allowance.
- Fleet: new Aircraft's story button (Alt+S). One aircraft's work, pilots, best and worst landings and everywhere it has been, read line by line from the airline's kept logbook. No extra FS Airlines calls.
- Tours: airports with a hard approach are gone from every tour except skill tours. Innsbruck (a localizer approach that ends in a visual turn) and London City (a steep glidepath) are out of the Alpine, turboprop and A220 tours, and the ski season tour now goes to Geneva, Turin, Salzburg and Lyon. A skill tour that has one says so, and is never featured for the month. A tour you already joined keeps its own airports.
- Tours: the Show box (Featured this month, My tours, All tours) no longer hangs and goes silent the first time you arrow in it.

## 1.27.1 - 5 December 2026
- When a scheduled flight only allows certain aircraft types and none of them is free at its departure, FSA Companion now says so instead of "No aircraft is available", for example: "BVI0367 is only flown with the Boeing 737-800, and none is free at EGNX. The aircraft free there, McDonnell Douglas MD-11 or Airbus A320neo, cannot fly it."
- Booking a flight from another airport in the Airline schedule list now checks for an aircraft that can fly it before your move there is paid. If there is none and you do not move one in, you are not moved and nothing is paid.

## 1.27.0 - 4 December 2026
- Tours: a new Tours tab with more than 170 tours, each a set of flights flown in order. There are capitals and island hops, around the world in forty flights, famous routes such as the Kangaroo Route, aircraft tours such as A350 Long Haul, A380 Hubs of the World and 777 Cargo Bonanza, and tours built from the airline's own schedule.
- Every airport on every tour has an ILS and a runway long enough for the tour's aircraft.
- Six tours are featured each month, the same six for every pilot, with a tour of the month. Filters find tours by kind, region, length and aircraft, and Search finds a name, an airport code or an aircraft.
- Join a tour and Fly the next leg books its next flight through the usual steps: a scheduled flight, a charter or a new schedule route, your move to the departure, and an aircraft moved there when none is free.
- A tour is separate from your bookings. Fly other flights and come back at any time; there is no time limit.
- After a flight that was a tour leg you hear which leg it was and what comes next, and you are congratulated when the tour is complete.
- You can see which other pilots are on each tour and how far they have got. This is worked out from the airline's logbook, so a pilot shows once they have flown a tour's first two flights in order (four for a tour that starts out and back).
- Tour legs are named in the Ready list, in Latest flights on the Airline tab, in Live flights and in the news of other pilots' reports.
- Booking an aircraft that another pilot last flew on an unfinished tour asks first, because they may be coming back for it. Moving such an aircraft asks too.

## 1.26.11 - 4 December 2026
- Booking a flight that leaves from an airport you are not at now asks whether to move you there, with the cost. It used to say "No aircraft is available" at that airport even when aircraft were standing there. This happened after choosing "Book a flight with this aircraft" in Fleets for an aircraft elsewhere and answering No to the move. Answering No again now says the flight was not booked, because FS Airlines only books from the airport you are at.

## 1.26.10 - 3 December 2026
- Answering No to the question before packages are loaded now says "No packages loaded." It used to say nothing, which sounded like a load that FS Airlines had not confirmed. No is the default button, so pressing Enter straight away answers No; press Y, or move to Yes first, to load them.
- The log now records the answer to that question, FS Airlines' reply to a load, and how many of the packages it then shows on the aircraft, so a load that goes wrong can be explained.

## 1.26.9 - 3 December 2026
- The question before packages are loaded now says plainly what Yes does. When some packages do not fit, it says they will stay behind and asks "Load the 33 packages that fit?", instead of "Load them?", which sounded as if it meant the ones that do not fit. Yes always loads only the packages that fit; No loads nothing.

## 1.26.8 - 3 December 2026
- Wrapped now ends with three goals for the next month, set from your own flying: a little more time in the air, your landing average, and something to explore (new airports, a new country, a longer flight or another type). The next month's Wrapped says how you did with each, and This month so far on the Wrapped button shows your progress.

## 1.26.7 - 3 December 2026
- Runway change by ACARS: from 400 miles out, if the ATIS on your network stops giving your landing runway, a Runway change message arrives with the new runway's figures only (landing distance available, ILS, flaps, Vref, landing distances, the wind on it now), so you can brief it in cruise. It must be seen twice in a row, so an ATIS changing over does not set it off.
- FSA Companion now follows which network you are on through the flight: VATSIM for the departure and SayIntentions for the arrival works, and the other way round. SayIntentions counts only while its program is running, so closing it switches straight away. An ATIS from the other network is not called updated.
- North Atlantic crossings: with the departure package, an Oceanic crossing message (entry and exit, track, level, Mach and how to request it on your network: natTrak on VATSIM, with every field filled in). Then a reminder to send the request about 75 minutes before entry, an entry message 10 minutes before (SELCAL, logon codes, squawk 2000, SLOP, contingency), a position report ready to read at each oceanic waypoint, and an exit message.
- The fuel checks now compare the wind with the plan's forecast, and say what a stronger headwind or tailwind means in minutes and fuel if it holds to the top of descent.
- The landing report says whether the approach was stable at 1,000 and 500 feet.
- Diversion suggestions in a weather warning now need a runway long enough for your aircraft type, say the fuel you would land with after a missed approach (from your SimBrief plan), and leave out airports beyond your fuel with the final reserve kept, naming them as beyond your fuel.
- The flight debrief has a new section, What the passengers said: a few comments from the cabin about your landing, timing and ride. Some are kind. Some are not.
- The competition news at start-up (last week's winners, who passed you) is now always spoken and never opens a window.
- Wrapped: your month with the airline in one window, from the flights FSA Companion already keeps. It comes up by itself once, in the first ten days of a month (the whole year in January), after the start-up speech. The Wrapped button on the Airline tab opens last month, this month, this year or last year.

## 1.26.6 - 3 December 2026
- After a diverted roster flight, a window offers the flight on to where you were going: fly on (booked straight away as your next roster flight), skip it, decide later, or cancel the rest of the roster. It is the airline's scheduled flight between the two airports when there is one, otherwise a charter in the roster's aircraft.

## 1.26.5 - 3 December 2026
- Rosters only go to airports that suit the aircraft: a long enough, hard runway, and a wide enough one for an A380 or 747-8. No more A321 into London City or A380 into a regional airport. This uses your navigation database and needs nothing from you.
- The real-world route figures now cover every airport in the airline's schedule, arrivals as well as departures, kept within a week; an airport newly added to the schedule is read the next day. With what is left of each day's allowance they also cover the busiest airports real airlines fly to that the airline does not serve yet, so rosters and Where to fly next can use routes on from them. The daily job also no longer misses a day when OpenSky's allowance is a little late coming back.

## 1.26.4 - 3 December 2026
- Rosters have their own place: choose Roster in How do you want to book on the Flight tab, where Create roster now sits with a short explanation. Add selected flight to roster stays with the Airline schedule.
- Fixed: a roster was built only from the flights FS Airlines lets you book where you are, so from Copenhagen 3 flights in 12 hours gave one six-hour flight to Doha. Only the first flight has to be bookable from where you are; the rest come from the whole schedule. The same request now gives three flights ending back in Copenhagen.
- A roster that has fewer flights than you asked for says why: the shortest flight onward and how long that would make the day, or that no flight goes on from there.
- Rosters never use light aircraft (the general aviation fleet, or types such as a Cessna 172 or Mooney elsewhere).
- With any aircraft, a roster prefers an airliner sized for the day: a 737 or A220 for two-hour hops rather than a 747. A business jet is used only when you choose it.
- Of several flight numbers for the same route, a roster takes one that runs today.
- Show another roster, once it has shown every roster of the full length, says so instead of claiming fewer flights fit.
- Taking a flight out of the middle of a roster says it leaves a gap; taking off the next flight while it is booked says it stays booked.
- When a roster's next flight has gone and the rest is built again, its first flight is one you can book from where you are, and a roster made with real-world routes may use them again.
- The message after Later now says Book next roster flight is at the top of the Flight tab (it said the Book tab).

## 1.26.3 - 3 December 2026
- When FS Airlines logs a landing over the maximum landing weight, you now hear by how much: FS Airlines' own maximum for the aircraft, what your simulator had it at on touchdown, and the difference. FS Airlines judges by its own maximum for the type, which can differ from your SimBrief airframe's and cannot be changed by pilots. When your simulator had the aircraft under that maximum, you hear so, and that FS Airlines counted a heavier weight than your simulator did.
- The Ready list warns when your SimBrief plan lands over the maximum landing weight, and by how much: FS Airlines' own maximum for the type once its client has shown it on a flight in that type (FSA Companion remembers it), otherwise the SimBrief airframe's.

## 1.26.2 - 3 December 2026
- Fixed: the Pilot list on the Flight tab could show "Budget:" with nothing after it. Windows' text recognition, which FSA Companion uses to read the FS Airlines client, sometimes skips a value in the client's pilot box. A line that comes back with no value is now read again on its own, enlarged, and the value filled in.

## 1.26.1 - 3 December 2026
- Fixed: the suggested departure stand was only checked against VATSIM again while FSA Companion's window was open, so with it in the tray a stand someone else parked on was never noticed. It is now checked every two minutes until the flight starts, window open or not. You still keep the same stand unless someone takes it.

## 1.26.0 - 3 December 2026
- New: rosters. Create roster, on the Airline schedule, makes a day of flights, each leaving from where the last one landed. Either FSA Companion builds it from the schedule (you give the number of flights, the time you have today, the aircraft and whether to end back home), or you pick the flights yourself one after another, or add the flight chosen in the schedule list. Your roster shows at the top of the Flight tab whenever you have one: Delete removes a flight, Clear roster removes it all. After each report, a window offers to book the next flight, cancel the rest, or wait. A roster stays until it is flown or cleared, however long you take.
- Rosters cope with what happens on the day: a diversion still counts, a flight booked by someone else or taken out of the schedule is replaced with the rest of the day built again, and flights filed while FSA Companion was closed are caught up. Pilots who may add routes can let a roster use routes real airlines fly that the airline does not yet, and are helped to add each one to the schedule when they get to it.
- New: crew-centre messages. A new message (maintenance updates, aircraft sales, messages from managers and pilots) opens in a window when FSA Companion is in front, and is spoken when it is not, never during a take-off or landing. Read my messages on the Airline tab shows your latest 60. It can be turned off in Settings.
- New: a Pilots list at the end of the Airline tab: who is flying, who has a flight booked with the flight and aircraft, and when each pilot was last active.
- The Booked, in the hangar list on the Live flights tab now says who booked each flight and with which aircraft.
- Unload my packages shows only when the booked aircraft may carry packages, and Load packages for this flight hides when there are none for your destination.
- Fixed: a turbulence or other SIGMET on the far side of the world could be reported as on your route (a flight from Montreal to Chicago was warned about Ulaanbaatar).
- Messages, the Pilots list and who booked come from the FS Airlines website, so none of them uses the airline's shared API allowance.

## 1.25.6 - 2 December 2026
- The Ready list's warning when a booking is over the maximum zero fuel weight now says how much of it is your packages. It suggests Unload my packages only when that would bring the booking within the maximum. Otherwise it says the rest is FS Airlines' own load, which you cannot change, and to load the aircraft to its maximum. It used to suggest unloading a 400-pound package on a booking 4,000 pounds over.
- The warning names the weights it used as "the B752 in your latest SimBrief plan", since that plan need not be for this flight.

## 1.25.5 - 2 December 2026
- Schedule updates in cruise come far less often. The expected arrival is now worked out from your ground speed averaged over 10 minutes, so a gust no longer swings it from one 15-minute step to the next, and an update comes at most once every 30 minutes. New setting: at most every 30 minutes, at most every hour, or off. The schedule report on reaching cruise comes either way.
- Suggest landing runway now asks ATC first: the arrival runway on the SayIntentions ATIS while SayIntentions is running, then a VATSIM arrival ATIS. The weather is used only when ATC names more than one runway or none. The wind cannot tell parallel runways apart, which is how it once suggested 16L while the ATIS gave 16R.
- Load packages for this flight never takes the aircraft over its maximum zero fuel weight. FS Airlines' free payload knows nothing of that limit; the weight now comes from your SimBrief plan for the booked type, or SimBrief's own figures for the type. You hear which limit applied and how many packages do not fit before anything is loaded. If the booking is already over, nothing is loaded and you hear by how much, and the Ready list says so too.
- When not every package fits, the set that pays the most is loaded, not just the best paying first. Priority packages still go first.
- New: earnings estimates. Each aircraft in the booking list says roughly what the flight would earn the airline and pay you, and Estimate earnings on the Airline schedule gives the full estimate, with the fare that would earn the most. They are learned from the airline's own flight log, so they use none of the API allowance.
- Your timings has moved from the Live flights tab to the Flight tab, below In flight. The Live flights tab now says that booked flights in the hangar have no details until they fly.

## 1.25.4 - 2 December 2026
- Fixed: the Pilot list on the Flight tab could show an old budget and airport. That list is read from the FS Airlines client, which fills it in only when it signs in, so after a transfer it still showed the airport and budget from before. It now shows where FSA Companion knows you are and your latest known budget, and says when the client still shows something else, for example "Location: EGCC (the client still shows EGLL, from when it signed in)".
- Fixed: the budget in the Pilot list could read "VS" instead of "v$".
- A transfer made on the FS Airlines website is picked up when your profile is next read (the Logbook tab, for example).
- Fixed: cancelling a booking while a flight was under way never offered to unload your packages, because the website cannot see an aircraft's packages then. The offer now comes straight after the booking is cancelled.

## 1.25.3 - 1 December 2026
- The arrival stand is checked against VATSIM once more, a few seconds after you leave the runway after landing. If it was taken during the approach, an Arrival stand changed message gives you a new one before you taxi in. Until now the last check was at 10,000 feet.

## 1.25.2 - 1 December 2026
- Fixed: a SimBrief plan's departure could jump a day. A 07:00 departure read as "behind you" earlier in the day and then as "11 hours ahead" after 19:00, because the plan was moved to whichever day was nearest. The plan now keeps the date you chose in SimBrief.
- A plan whose departure is more than 12 hours from now is not used for timings, since there is no telling which day was meant. The Ready list and Your timings say so and ask for a new SimBrief plan; your FS Airlines booking is not affected. Plan in SimBrief then keeps the old route but sets the departure to 30 minutes from now, today, instead of copying the old time. A new plan is picked up within 3 minutes, until take-off.

## 1.25.1 - 1 December 2026
- Takeoff and landing data: the other runways come the likeliest first (most into the wind now, a tailwind runway last), the engine-failure distances have a line of their own, and the planned wind says which side the crosswind is from.
- New setting: runway lengths and distances in feet and metres, feet only, or metres only.

## 1.25.0 - 1 December 2026
- New: Passport, Airports visited and Aircraft types on the Logbook tab: every country and airport you have flown to with the day you first went there, and your hours on each type, from your whole FS Airlines record.
- New: the flight debrief has a Your milestones section: a new airport or country and how many that makes, your first flight in a type or your first back in one after two months, hours on a type, career milestones (now including passengers carried) and the anniversary of your first flight with the airline. It is always there when there is something to say, even with the friendly competition news turned off.
- New: ATC on VATSIM. The VATSIM tab lists every airport with a controller online now, and the busiest airports say who is controlling. When you book, the confirmation says who covers each of your two airports. Where to fly next suggests flights to airports with ATC online. A centre or approach controller working the airspace over an airport counts, worked out from VATSIM's own map data (downloaded once a week), so an airport is never called "no ATC" while a centre is covering it. A setting turns it off.
- New: Dust off a type, in Where to fly next: a type you know but have not flown for two months.
- ACARS: press Delete on a message to remove it from the list.
- New: Ctrl+Alt+Shift+R reads an ACARS message in full from any program, the oldest unread first; with nothing new it steps back through the messages. The key can be changed in Settings.

## 1.24.3 - 1 December 2026
- The VATSIM tab no longer freezes the app while it first reads VATSIM: the live traffic and events are now read in the background, and airport lookups are much faster everywhere.

## 1.24.2 - 1 December 2026
- New: Fly this challenge (Enter, or Alt+L, on a challenge) takes you through it step by step: where from (where you are, or an airport you type), where to (a route challenge's routes, the places still to visit with whether a scheduled flight goes there, or an airport you type for a country or continent challenge), then the scheduled flight, or a charter or a new schedule route when there is none. You are moved to your departure, and an aircraft moved there when none is free, each with the cost first; the aircraft list starts on a type the challenge needs.
- Challenges read your flights again after each flight, so a place you have just flown to counts and is not offered again.
- Find flights for a challenge with several places gives a suggested order through them, saying where a charter is needed.
- The any-time challenges (Queen of the Skies, European Capitals, Century and the rest) count flights from 1 December 2026, so they are a goal for everyone rather than already done by years of flying. Who completed them now shows the day each did.
- When your flight completes a challenge, you are always told: it leads the debrief, or a window or speech says so with the debrief off, even when the friendly competition news is turned off.
- Other pilots completing an any-time challenge are now announced too.
- VATSIM events: each scheduled flight says whether you would land (or leave) during the event, before it starts or after it ends, and the ones that fit come first.

## 1.24.1 - 1 December 2026
- New challenges, the real world's great long hauls, each one nonstop flight: Project Sunrise (Sydney to London or New York), The Longest Flight in the World (Singapore to New York), The Kangaroo Route (Perth to London), Kia Ora New York, Desert to Down Under, Texas to Melbourne, Over the Pole, Africa to America, Barbados by Concorde and Seventeen Hours. 83 challenges in all.
- Every challenge airport has a proper ILS: Lugano and Sion are gone (their approaches are offset IGS approaches that end in a visual turn), and so is Gibraltar.
- Short runways are back where they have an ILS (London City, Vagar, Bern), marked "only for small aircraft such as the 737-600, A318, A319, A220 or E-jets" in the challenge and on each flight there.

## 1.24.0 - 1 December 2026
- New, ACARS: the ATIS on the network you fly on, SayIntentions or VATSIM, for the departure when the flight starts and for the destination with the arrival package. It is watched every half minute, and a new information letter arrives at once ("ACARS: VATSIM arrival ATIS updated, information Golf"). Flying offline, there is none.
- New, ACARS: fuel checks against your SimBrief plan on reaching cruise, halfway and at the top of descent, with the expected landing fuel. Below the plan's minimum, or a landing fuel under the alternate fuel and final reserve, is spoken at once.
- New, ACARS: en-route weather warnings. Only a SIGMET your route still to fly passes through, at your planned altitude there, while it is in force: never the hundreds elsewhere. The flight plan message says whether any affects your route.
- Every ACARS message is now announced, the airborne and landing reports and airline news included. During the take-off and the landing the announcement waits and comes as soon as you are clear, so nothing is dropped and nothing talks over the busiest moments.
- On reaching cruise, the schedule report and the first fuel check come with one announcement.
- New: challenges, 73 of them, every airport with an ILS. Seasonal ones every year (Christmas Run to Lapland, Aurora Hunter, Ski Shuttle, Cherry Blossom Season, Greek Island Hopper, Oktoberfest, The Count's Castle and more), weekly and monthly ones (Busy Week, Passport Stamps, Butter Month, Red-Eye, Spotless Ten), and lasting ones (Queen of the Skies, The Speedbird Route, Tricky Approaches, The Nordic Five, European Capitals, Around the World, Feather, Century). Choose Challenges in How do you want to book on the Flight tab: what you still have to do, your progress, who in the airline has completed each, and flights in the schedule that count towards it, to book or charter.
- The Airline tab lists who has completed each challenge running now. Another pilot completing one is said with their report ("Gus Pacleb has completed the Christmas Run challenge."), and your own leads the debrief. New challenges can be added on GitHub without a new version.
- New, ACARS: the arrival traffic on VATSIM in the arrival package (how many aircraft are heading for your destination, the nearest named, and whether to expect holding), and the arrival report's fuel against your SimBrief plan: trip fuel, landing fuel, and fuel used gate to gate.
- Fixed, found in a review of the whole app:
  - After restarting FSA Companion during a flight, ACARS carries on: the messages are read back, and the ATIS, fuel checks and arrival package continue. The takeoff data is never sent in the air after a restart.
  - Where to fly next could book a route from the other list (real-world routes or suggestions) when Fly this one was pressed while the list was still loading.
  - Offering to move an aircraft froze the window for a few seconds with a large fleet.
  - An aborted flight no longer stays in Your timings.
  - The on-time record, the ACARS messages and the real-world routes are saved so that a crash mid-save can never lose them.
  - A timed-out aircraft move or repair now says it may have gone through, and to check the Fleet tab before paying again.
  - The load sheet line for a flight with no passengers or cargo, and the zero fuel weight advice for an aircraft heavier empty than FS Airlines' whole figure, now read properly.
  - The arrival point uses only a SimBrief plan for this flight; an old plan for another route could bring the arrival package in the climb-out.
  - Request weather no longer moves the screen reader's focus, and pressing it twice no longer sends two.
- New setting, General tab: Weights, as your FS Airlines account (as before), or always kilograms, or always pounds.

## 1.23.0 - 1 December 2026
- New: ACARS messages in the Flight tab while you fly, under the In flight list, newest first. Each message is a list you read one line at a time.
- How you are told: anything to act on now is still spoken in full (poor weather, a hard landing, penalties, the airline's policy). Anything easy to miss is an ACARS message: a short, quiet chime and its type, for example "ACARS: arrival stand allocation." Messages arriving together chime and are announced once.
- The messages, modelled on an airline's:
  - When the flight starts: the final load sheet, takeoff data, departure weather with the VATSIM ATIS, the flight plan (route, levels, alternates and the full fuel breakdown) and the departure NOTAMs.
  - Off blocks, airborne, landing and arrival reports with the fuel on board, a schedule report on reaching cruise and schedule updates in cruise.
  - Before the top of descent: the landing data, arrival weather with the ATIS, the alternates' weather, the arrival NOTAMs, and the arrival stand.
  - An arrival stand change, a newer weather report 80 miles out, a weather warning to read again, and other pilots' flight reports as airline news.
  - A weather request for any airport, from the box under the list.
- The arrival stand is now an ACARS message instead of being spoken, and comes before the top of descent: 200 miles out, or earlier when your SimBrief plan's top of descent is further out. The departure stand is unchanged, shown in the booking before you load in.
- Takeoff and landing data from your SimBrief plan in plain English: flaps, the thrust setting in words, V-speeds, Vref, runway lengths, landing distances dry and wet with the safety margin, and the wind on the runway as planned and from the latest report. The planned runway comes first, then every other runway.
- NOTAMs cut down to what matters to an airliner (runways, ILS and navaids, the airport, taxiways, stands, de-icing, the procedures you will fly), in force during the flight, the planned runway's first, abbreviations written out, and how many were left out.
- Weather in words: each METAR and TAF read out fact by fact, with the reports as issued last.
- When you are running 15 minutes or more late, the company asks for the reason once a flight. Choose it under the message and press Send reason. It goes into the debrief and your on-time record, and My career says which reason you give most.
- Cruise and the descent are judged by FSA Companion from the simulator, not taken from the FS Airlines client, which calls an early level-off "Cruise" and switches between Climb, Cruise and Descent when you are roughly level. Cruise is a minute level near your SimBrief plan's cruise altitude, or 8 minutes level when held lower or with no plan. The schedule report, the updates in cruise and the arrival package follow it.
- The schedule times are no longer read out in full: they are in the ACARS reports. The setting on the FS Airlines tab is now "Say when an ACARS message arrives", with "Play the ACARS chime" beside it.

## 1.22.1 - 1 December 2026
- Before you pay for a standard transfer, the price question now says the aircraft cannot be booked until it has arrived, so nothing can be flown with it before then. You hear the same after the move, with when it arrives.

## 1.22.0 - 1 December 2026
- New, Where to fly next: **Show** Real-world routes. Every one of the airline's flights from where you are that real airlines fly, busiest first, each with the closest-type aircraft at your airport, or, when none there can fly it, an offer to move one when you press Fly this one.
- New: the aircraft list when you book ends with **Move another of the airline's aircraft here**. It lists the airline's free aircraft elsewhere, the closest types first, tells you the cost, and once the aircraft has arrived it is chosen in the list. This works for every booking: the schedule, your SimBrief plan and every suggestion.
- Moving an aircraft offers only the kinds of transfer the website offers at that moment. When no instant transfer is on offer, the standard one is still there; before, the whole move was refused as "cannot be moved". Quotes and moves go through the website, not the airline's API allowance.
- A standard transfer now says how long it takes in hours and minutes, and when the aircraft should be there: "arrives in about 18 hours 24 minutes, around 07:35 UTC tomorrow".
- The aircraft list starts on the closest type to the one wanted: the same type, else the same family (an A321 for an A320neo), and the same for your simulator's aircraft.

## 1.21.1 - 1 December 2026
- Fixed: 1.21.0 froze for over a minute when it started, and Windows closed it as not responding. Checking the schedule's times looked up each airport in the navigation database one flight at a time, over 7,000 lookups, while the window waited. It now reads all airports in one go, away from the window, and takes a fraction of a second. If 1.21.0 will not open for you, download 1.21.1 from the releases page and extract it over your FSA Companion folder.

## 1.21.0 - 1 December 2026
- New, Where to fly next: Real-world route. The airline's flights from where you are that real airlines fly too, with how often and on which types ("Flown 9 times on 30 November in the real world, mostly A320 family and 737."), and an aircraft of a type that flies it where there is one. No airline is named. The figures come from the OpenSky Network, refreshed every night.
- New: the Ready list starts with your departure stand and ends with a brief of the flight: the load sheet with the zero fuel weight to load to, the fuel, and your planned off-blocks and on-blocks times.

## 1.20.0 - 1 December 2026
- The schedule lists show each flight's flight time instead of the schedule's clock times, which only confused: you fly a booking whenever you like. Where FS Airlines' times are impossible for the distance (about half of BVI's schedule, many with the 50-minute "09:30 to 10:20" default on long flights), the flight time is estimated from the distance and says "about", and the flight length filter uses it. SimBrief gets the estimated arrival instead of an impossible one.
- New: your on-time record. Every flight with a SimBrief plan is kept on this computer: the debrief says how you are doing ("That is 3 on-time arrivals in a row, and 8 of your last 10."), and My career on the Logbook tab lists your on-time share, average arrival, streak and the flight closest to its plan.
- New: Help, Save logs for support. One zip on your desktop with FSA Companion's logs and the FS Airlines client's last three, to send to whoever is helping you. No usernames, passwords or settings in it.
- Pilots whose FS Airlines account is set to pounds: weights on the website's pages are now read in pounds too, so the zero fuel weight check, the packages figures and the F5 booking check work for them.

## 1.19.2 - 1 December 2026
- Fewer calls on the airline's shared FS Airlines allowance:
  - A refused sign-in (wrong password, or a pilot the airline has not accepted yet) is not tried again for 10 minutes, or until you change the sign-in in Settings. Before, every part of the window asked again: one new pilot was refused 20 times in 4 minutes.
  - F5 on the Flight tab before you fly checks your booking on the FS Airlines website first, which uses your own sign-in, not the shared allowance. If the website shows the same flight, aircraft, passengers and cargo, and the same packages weight, the API is not asked. Anything different, or a website that cannot be read, asks the API as before.
  - The airline's schedule, the biggest answer FS Airlines gives (over 3,600 flights), is no longer downloaded again by each step of a booking: a copy from the last 10 minutes is used. Pilots in training no longer download it at every start: the training flights are read again when the copy is over 2 hours old. Refresh and F5 still read it fresh.

## 1.19.1 - 1 December 2026
- The off-blocks time is spoken again when you move off the stand, as one short sentence ("Off blocks 12 minutes late."), waiting for anything already being said. The cruise summary then leaves it out.

## 1.19.0 - 1 December 2026
- Plan in SimBrief no longer adds packages to the cargo: measured on a real booking, FS Airlines' booking cargo and its own SimBrief link already include them (75 kg of cargo plus 5,400 kg of packages was booked as 5,475, and sent to SimBrief as 5.815 with the cabin crew). FS Airlines' link is now left exactly as it is.
- When SimBrief has trimmed your cargo to stay within the aircraft's maximum zero fuel weight, the Ready list now says that is fine, instead of reporting a mismatch.
- New: copy from any list. Ctrl+C copies the line you are on; Ctrl+A then Ctrl+C copies the whole list, so you can paste it into a message. The Applications key offers both.
- The Ready list's zero fuel weight warning now says why, when it can: an add-on aircraft that weighs more or less empty than FS Airlines counts for its type gives a different ZFW even with the booked load. It says how much is the aircraft, whether your load matches the booking, and the payload that gives FS Airlines' figure.
- No more false "stopped tracking" after landing. The tracker goes quiet for a minute or more while End flight sends the report; after touchdown, on the ground, only a silence of 3 minutes is mentioned, with a pointer to Upload Report.
- The log now records what the Ready list found, not only how many things, with the weights it compared.
- New, Live flights tab: a Your timings list. Off blocks, airborne, landed and on blocks, each planned against actual, or expected once you are airborne, with your taxi, flight and block times. After the report it keeps your last flight's times until the next flight.
- On time is now in the overview too: your own line on the Live flights tab, and the status hotkey's sentence, end with where you stand against your SimBrief plan, for example "12 minutes behind schedule", "on schedule" or "on blocks 3 minutes early, on time". FS Airlines gives no penalty for being late; this is for your own interest.
- On time now speaks only at calm moments: nothing at pushback or on the taxi out, one summary on reaching cruise (how the departure went and the expected arrival), updates only in cruise, and the verdict when you press End flight.
- On blocks is now when the aircraft stopped with the parking brake set. The FS Airlines client's own "On Block" is the moment End flight is pressed, which can be minutes after parking.

## 1.18.0 - 1 December 2026
- New: On time. With your SimBrief username set, your flight is kept against your SimBrief plan's times: off blocks, take-off, landing and on blocks. You hear how you did at off blocks and on blocks, and in the air when you fall 15 minutes behind or get 15 minutes ahead ("You are about 15 minutes behind schedule. Expected on blocks 19:20 UTC."). Arriving within 15 minutes counts as on time. The In flight list has a Schedule line and the debrief an On time section. Times follow the simulator's clock, so sim rate and pauses do not count against you. New setting to turn the spoken updates off.
- Plan in SimBrief now adds the packages loaded on the aircraft to the cargo, and always sends the booking's passengers and cargo.
- The SimBrief plan check no longer counts the passengers' bags as cargo. SimBrief's cargo figure includes the bags and FS Airlines' does not, so a plan with the right freight was reported as not matching. Packages on board are now counted too.

## 1.17.0 - 1 December 2026
- The briefing's route is now called "FS Airlines route", because it is FS Airlines' own and does not follow SimBrief. The line after it is your latest SimBrief route, read again when the flight is refreshed and when you come back to the window, so a route you choose in SimBrief after booking shows up.
- "Landing VS" is no longer called a penalty. The tracker lists it under Penalties/Events on every landing, but it costs nothing: FS Airlines only marks a landing down as "Hard landing", above 600 feet per minute. It is no longer announced as "FS Airlines penalty" or counted in the penalties; its figure is in the Touchdown line.
- The global hotkeys can now be changed: Settings, General tab. Choose the modifier keys (Ctrl+Alt+Shift, Ctrl+Alt, Ctrl+Shift or Alt+Shift) and the key for each. The standard keys stay Ctrl+Alt+Shift+A and S.

## 1.16.1 - 30 November 2026
- Tracker freezes: the trigger is now proven. The tracker stalled when FSA Companion pictured its hidden window to read it. Reproduced on demand: left alone it never stalled; pictured, it stalled within a few pictures every time and stayed stalled until one wake-up message was sent.
- The wake-up message is now also sent straight after every picture, and four times a second instead of twice. Tested with 441 pictures in two minutes: the longest the tracker stood still was a fifth of a second.

## 1.16.0 - 30 November 2026
- The update offer now shows what is new: the changes in every version newer than yours, in a list you can arrow through, before you choose Update now or Later.
- New: Help, What's new shows the full changelog.
- GitHub release notes now start with the version's changes.

## 1.15.1 - 30 November 2026
- A crash penalty now exits the tracker at once, without waiting for the aircraft to slow down.
- The never-submit exit presses OK on the tracker's "Confirm to abort the flight" question in a way that works even though the hidden tracker's message is never the active window.
- After a water landing or a crash the simulator may never report the aircraft on the ground; the exit now also goes ahead after 20 seconds at a standstill.
- The instructions now say to answer OK (the tracker's question has OK and Cancel, not Yes and No).

## 1.15.0 - 30 November 2026
- Tracker freeze fix made sturdier: the wake-up message is now sent twice a second from its own background thread, so nothing FSA Companion is busy with can delay it. The log records that the wake-ups are reaching the tracker.
- Closing FSA Companion while a flight is being tracked now asks first (No is the default). If you close anyway, or FSA Companion fails, the tracker is put back on the desktop so it keeps tracking.
- If the tracker goes silent in flight you are told after 20 seconds (was 60) and asked to hold your altitude, because a climb or descent it does not see is what makes it abort the flight. You hear when it is tracking again. No warning while the simulator is paused.
- Tracker messages: a message box with only an OK button is pressed for you after a minute, and you are told. A question with a choice is never answered for you, but you are reminded every three minutes. New setting to turn the OK press off.
- The tracker's "Flight Aborted" message now ends the flight in FSA Companion at once. Before, FSA Companion carried on as if the flight was still under way (it picked an arrival stand an hour and a half after an abort).
- "Has started" is said once per flight. A flight that drops off the live map and comes back is not announced again (one flight was announced four times).
- Debrief: when FS Airlines recorded no landing rate, the touchdown figure is FSA Companion's own measurement, and it says so.
- New, Fleet tab: Repair this aircraft. Reads the repair quote (condition, work needed, days out of service, cheapest maintenance centre, FS Airlines' own price, airline balance) and repairs only when you answer Yes. Only shown to accounts that manage aircraft.
- New: destination weather. At 200 and 80 nautical miles from the destination, its weather is read from the public aviation weather service and shown in the In flight list. If it is poor you hear a warning with up to two nearby airports that have better weather and a long enough runway. The nearby-airport list on the Divert page shows weather too. New setting to turn it off.
- New: landing trend. After each flight and on the Airline tab: the average of your last ten landings against the ten before, and the aircraft type you land best.
- Fewer FS Airlines calls: when another pilot's flight leaves the live map, the airline log is first checked against the website (free) and only read from FS Airlines when something new was filed. On today's logs that would have saved 18 of 71 calls.

## 1.14.0 - 30 November 2026
- The tracker freezes are fixed. The FS Airlines tracker could stop tracking for 2 to 30 minutes while the flight carried on, and then abort the flight when it woke up. The tracker was waiting for a window message that never came while it was hidden. FSA Companion now sends it a harmless empty message once a second, which keeps it tracking.
- If the tracker ever does go silent in flight, you are told after a minute, and the phase line says since when it has not tracked.
- Training flights: every training aircraft at the departure airport is now offered. Before, they could all be refused.
- Plan in SimBrief: a direct-only (DCT) route is no longer copied forward or written into the schedule. An empty route is left for SimBrief to fill.
- Arrival stands: if SayIntentions has assigned you a gate at the same destination, that gate is used.
- Logging: the tracker's message boxes are logged when they open and close, and a freeze log records what the tracker was doing.

## 1.13.1 - 30 November 2026
- Briefing and weather lines are kept when the Flight tab refreshes.
- The hotkey brings an open dialog to the front.
- A check box you have just changed is not flipped back by a refresh.
- Focus moves off a button when it becomes unavailable.
- The updater puts the old version back if copying the new one fails.

## 1.13.0 - 30 November 2026
- In flight, the tracker's window is only pictured when there is a reason (a change, a key press, a new phase), not every second.
- A freeze log was added to find the cause of the tracker freezes.
- Fixes from a full review: the no-stand notice is said once; numbers read correctly on any Windows language; other pilots' reports are announced once; a touchdown of 0 is not called a butter landing; paid moves only happen once the aircraft is settled; double presses are ignored on paid actions.

## 1.12.9 - 30 November 2026
- The debrief's sections are each in their own list (Tab between them), and the friendly competition is easy to find.

## 1.12.8 - 30 November 2026
- One window after a flight: the next training step is a button in the debrief, not a second window.

## 1.12.7 - 30 November 2026
- The tracker is kept from Windows power throttling.
- Clear sign-in message for pilots whose BVI application is not yet accepted, or who belong to another airline.
- The tracker's autosave is set to None as a precaution.

## 1.12.6 - 30 November 2026
- Nothing is paid that is not used: your own move is agreed before an aircraft is moved.
- Training flights do not offer an aircraft move (trainees cannot transfer aircraft).
- Your location is re-read before moves.

## 1.12.5 - 30 November 2026
- The schedule is kept for a day instead of a week, so changed training flights show up.

## 1.12.4 - 30 November 2026
- A free aircraft is checked for before you pay to move yourself.
- Charter tab: Move an aircraft here.
- Weather comes from the public METAR service.
- Your sign-in is kept across restarts for an hour.

## 1.12.3 - 30 November 2026
- A paid aircraft move always confirms its price, with No as the default.
- The Fleet tab follows moves.
- A charter pays nothing until the destination and aircraft are certain.

## 1.12.2 - 30 November 2026
- VATSIM tab: Fly into and Fly out of an airport, step by step.
- Flight tab: Move me to an airport.
- Routes with locked airports are recognised when updating the schedule.

## 1.12.1 - 29 November 2026
- Move an aircraft from the app, by instant or standard transfer.
- Fleet tab: Move this aircraft.

## 1.12.0 - 29 November 2026
- New VATSIM tab: events and the busiest airports, flown through the usual booking steps.
- When no aircraft is at the departure airport, you can pick a free one to move there.
- Many review fixes to the schedule update, the abort detection and the debrief.

## 1.11.1 - 29 November 2026
- The Fleet tab and booking lists show each aircraft's status and when it last flew.

## 1.11.0 - 29 November 2026
- Training welcome for new pilots, with training flights, progress and congratulations on passing.
- Where to fly next suggests flights from other airports too.
- The app notices when the tracker stalls or resets in the middle of a flight.

## 1.10.0 - 29 November 2026
- Flight debrief after every flight: a mark out of 100, landing, approach and money.
- Share my flight.
- Race the clock against the route record.
- Where to fly next: suggested flights with a reason for each.
- Aircraft condition is shown in lists and when booking.

## 1.9.1 - 29 November 2026
- Booking from a SimBrief plan updates the schedule's times as well as its route.

## 1.9.0 - 29 November 2026
- Booking a scheduled flight from your SimBrief plan updates that route in the schedule (pilots with schedule rights).
- Climb, Cruise and Descent are only spoken after holding for 30 seconds.
- Your location is correct straight after a filed report.

## 1.8.6 - 29 November 2026
- Stand news is no longer cut off when you are sitting in the list.

## 1.8.5 - 29 November 2026
- Fewer calls on the shared FS Airlines key.

## 1.8.4 - 29 November 2026
- You are never listed as "Also flying".
- Clearer button names: Say flight summary, Show FS Airlines briefing.

## 1.8.3 - 29 November 2026
- The arrival stand is the first line of the In flight list in the air.

## 1.8.2 - 29 November 2026
- In the air, the In flight list leads the Flight tab; pre-flight buttons are hidden.

## 1.8.1 - 29 November 2026
- Your own flight's phase on the Live flights tab is live.

## 1.8.0 - 29 November 2026
- Other pilots' reports are announced: rating, landing rate, earnings and landing achievements.
- Latest flights show what each flight earned the airline.

## 1.7.1 - 29 November 2026
- Aborted flights are caught, and the Flight tab says how to end them.

## 1.7.0 - 29 November 2026
- Stand suggestions for departure and arrival, checked against VATSIM so the stand is free.
- Fewer FS Airlines calls.

## 1.6.1 - 29 November 2026
- Positions are given from major cities, countries and seas.
- Other pilots' distance and direction from you.

## 1.6.0 - 29 November 2026
- New Live flights tab: who is flying and where, booked flights, the last 5 flights, and spoken notices.

## 1.5.1 - 29 November 2026
- The booked flight line no longer says Boarding in the air.

## 1.5.0 - 28 November 2026
- Far fewer FS Airlines calls, to stay within the shared key's allowance.
- Fleet tab offers to move you, and shows fresh aircraft positions.

## 1.4.5 - 28 November 2026
- Friendly competition news is shown in a window.

## 1.4.4 - 28 November 2026
- The speed warning follows the tracker's real rule (above 260 knots below 10,000 feet for 60 seconds).

## 1.4.3 - 28 November 2026
- Fuel and weights are given in your FS Airlines unit (kilograms or pounds).

## 1.4.2 - 28 November 2026
- The tracker is started on Read Only fuelling, so it does not overwrite the fuel in your aircraft.

## 1.4.1 - 28 November 2026
- Plan in SimBrief takes the route and departure time from a matching SimBrief plan.

## 1.4.0 - 28 November 2026
- Friendly competition: weekly rankings, personal bests, streaks, goals and awards.
- The app starts the FS Airlines tracker, logs it in and hides it in the tray.

## 1.3.0 - 28 November 2026
- In flight view on the Flight tab, with the touchdown rate at the top after landing.
- BVI virtual policy built in: you are told if a flight is OK to submit, and a hard landing is not submitted by mistake.

## 1.2.0 - 28 November 2026
- At start, the app says where you are and who leads this week's standings.

## 1.1.1 - 28 November 2026
- Country filter fixed. Move buttons are shown only when you are away from the airport.

## 1.1.0 - 28 November 2026
- One Flight tab from booking to the last flight.
- Book from your latest SimBrief plan; add a route to the schedule.
- Airline tab with the week's big hitters; Logbook with career and reports.
- The app updates itself.

## 1.0.4 - 27 November 2026
- Book tab reorganised: flight type first, then scheduled flight or charter.

## 1.0.3 - 27 November 2026
- Update notice at start and a Help menu check.
- Clear message when the English text recognition is missing.

## 1.0.2 - 27 November 2026
- Alt+F4 and File, Exit quit the app; Escape minimises it.
- First run opens Settings.

## 1.0.1 - 27 November 2026
- Offline guide on F1.

## 1.0.0 - 27 November 2026
- First release: a standalone, screen-reader friendly companion for FS Airlines and BVI virtual.
