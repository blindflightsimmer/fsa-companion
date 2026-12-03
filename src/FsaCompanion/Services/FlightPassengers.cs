namespace FsaCompanion.Services;

/// <summary>What the passengers' comments are made from: the debrief's own findings.</summary>
/// <param name="TouchdownFpm">The landing rate, null when the landing was not recorded.</param>
/// <param name="TouchdownAlongFt">Where the wheels met the runway, feet past the threshold (negative short of it); null when not known.</param>
/// <param name="Bounced">The aircraft bounced.</param>
/// <param name="Score">The debrief's score out of 100.</param>
/// <param name="TurbulenceG">The largest load away from 1 g in the air above 2,000 feet with the wings nearly level (bumps, not turns).</param>
/// <param name="MaxBankDeg">The steepest bank in the air.</param>
/// <param name="LateMinutes">How late on blocks against the SimBrief plan (negative early); null without a plan.</param>
/// <param name="Passengers">Passengers carried, null when not known; 0 on a cargo flight.</param>
/// <param name="Seed">Picks the comments, so the same flight always reads the same.</param>
public sealed record PassengerFacts(int? TouchdownFpm, double? TouchdownAlongFt, bool Bounced, int Score, double TurbulenceG,
    double MaxBankDeg, int? LateMinutes, int? Passengers, long Seed);

/// <summary>
/// Pure: what the passengers said, for the debrief: a few made-up comments from the cabin, picked from the flight's
/// own figures (the landing above all, then a bounce or where on the runway, lateness, a rough ride or a steep bank,
/// and an overall verdict). Light-hearted; never more than four. A cargo flight gets the cargo's opinion instead.
/// The same flight always gives the same comments.
/// </summary>
public static class FlightPassengers
{
    public static List<string> Comments(PassengerFacts f)
    {
        var rnd = new Random(unchecked((int)(f.Seed ^ (f.Seed >> 32))));
        string Pick(params string[] options) => options[rnd.Next(options.Length)];
        var seats = new HashSet<string>();
        string Seat()
        {
            for (int i = 0; i < 20; i++)
            {
                string s = $"{rnd.Next(1, 39)}{"ABCDEF"[rnd.Next(6)]}";
                if (seats.Add(s)) return s;
            }
            return "12C";
        }
        var l = new List<string>();
        if (f.Passengers == 0)
        {
            l.Add("The cargo has no complaints. It never does.");
            if (f.TouchdownFpm is > 600) l.Add("The boxes in the rear hold would like a word about that landing.");
            else if (f.TouchdownFpm is <= 150 and > 0) l.Add("Not one parcel moved. The loaders are impressed.");
            if (f.LateMinutes is >= 30) l.Add($"Somewhere a customer is refreshing a tracking page that still says out for delivery.");
            return l;
        }
        string Say(string text) => $"Passenger in {Seat()}: \"{text}\"";

        if (f.TouchdownFpm is int fpm && fpm > 0)
            l.Add(Say(fpm switch
            {
                <= 60 => Pick("Wait, have we landed? I'm still waiting for the bump.",
                              "Somebody give this pilot a raise. I didn't spill a drop of my gin.",
                              "Was that the runway or a cloud? Butter."),
                <= 150 => Pick("Lovely landing. Didn't even wake the baby in row 12.",
                               "Smooth. I barely noticed we'd touched down.",
                               "That was gentle. My coffee survived."),
                <= 300 => Pick("Nice and solid. Like a proper airline.",
                               "Good landing. I'll give it a seven.",
                               "Firm handshake of a landing. I respect it."),
                <= 450 => Pick("Bit firm, but we're down. I'll take it.",
                               "Well, that's one way to tell us we've arrived.",
                               "My dentures are still in. Just."),
                <= 600 => Pick("Jesus Christ, what was that landing?",
                               "Did we land or were we shot down?",
                               "I think my spine is now two inches shorter."),
                _ => Pick("WHAT was that? The overhead bins opened on their own.",
                          "What's this pilot smoking? I'm writing to the airline.",
                          "I've had gentler landings falling off my bike. My mum is crying."),
            }));

        if (f.Bounced)
            l.Add(Say(Pick("We landed twice. Do I get double air miles?",
                           "Boing. I've been on bouncy castles with less bounce.")));
        else if (f.TouchdownAlongFt is double a && a < 0)
            l.Add(Say("Pretty sure we touched the grass before the runway."));
        else if (f.TouchdownAlongFt is double b && b > 3000)
            l.Add(Say(Pick("We used every inch of that runway, didn't we?", "I thought we were going to taxi into the sea.")));

        if (f.LateMinutes is int late)
        {
            if (late >= 60) l.Add(Say($"{late} minutes late. I've aged a year. Is it breakfast or dinner now?"));
            else if (late >= 15) l.Add(Say(Pick($"How late are we? {late} minutes? My connection's gone.",
                                                $"{late} minutes late. I could have driven.")));
            else if (late <= -10) l.Add(Say("Early? Who is this pilot, and can they fly all my flights?"));
            else if (Math.Abs(late) <= 3) l.Add(Say("On time to the minute. Is that even allowed?"));
        }

        if (f.TurbulenceG >= 0.6) l.Add(Say("I saw my life flash before my eyes. Twice."));
        else if (f.TurbulenceG >= 0.35) l.Add(Say("The seatbelt sign was on for a reason. My tomato juice is now on the man next to me."));
        else if (f.MaxBankDeg > 35) l.Add(Say("Why were we banking like a fighter jet? I didn't pay for an airshow."));

        if (l.Count < 4)
        {
            if (f.Score >= 90 && f.TouchdownFpm is int ok && ok <= 300 && f.TurbulenceG < 0.35)
                l.Add(Say(Pick("Wow, what a pro pilot. Can I get an autograph?", "Ten out of ten. Would fly again.")));
            else if (f.Score < 60) l.Add(Say("I've booked my way home by train."));
        }
        return l.Take(4).ToList();
    }
}
