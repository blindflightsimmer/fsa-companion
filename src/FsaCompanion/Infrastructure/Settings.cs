using System.Text.Json;

namespace FsaCompanion.Infrastructure;

/// <summary>
/// Everything the pilot can set. The airline defaults to BVI virtual and its key
/// (<see cref="Services.FsaDefaults"/>); VaId 0 / an empty key mean "use the default". The password is stored only
/// DPAPI-protected (<see cref="Services.FsaSecret"/>), readable by the same Windows account alone.
/// </summary>
public class UserSettings
{
    public bool FsAirlinesEnabled { get; set; } = true;
    public bool FsAirlinesSpeakEvents { get; set; } = true;
    public bool FsAirlinesPenaltyGuard { get; set; } = true;
    public bool FsAirlinesSpeakReport { get; set; } = true;
    public bool FsAirlinesFixClientLabels { get; set; } = true;

    /// <summary>The airline's hard-landing rule: a touchdown FS Airlines records harder than this (feet per minute)
    /// makes FSA Companion exit the client so the flight is not submitted. 0 switches it off.</summary>
    public int FsAirlinesHardLandingLimitFpm { get; set; } = 800;

    /// <summary>The airline's rule for penalties that must never be submitted (wrong airport, crash, ...; FsaPolicy.NeverSubmit):
    /// FSA Companion exits the client the same way as after a hard landing.</summary>
    public bool FsAirlinesExitOnPolicyPenalty { get; set; } = true;

    /// <summary>Start the FSAirlines client when FSA Companion starts (FsaClientLauncher).</summary>
    public bool FsAirlinesStartClient { get; set; } = true;

    /// <summary>When FSA Companion starts the client, switch on the client's own automatic login first (it needs a saved login).</summary>
    public bool FsAirlinesClientAutoLogin { get; set; } = true;

    /// <summary>When FSA Companion starts the client, set its Aircraft fueling method to Read Only first (FsaClientLauncher.WithReadOnlyFuel).</summary>
    public bool FsAirlinesClientReadOnlyFuel { get; set; } = true;

    /// <summary>When FSA Companion starts the client, set its own autosave to None first (FsaClientLauncher.WithAutosaveOff),
    /// as a precaution against the client freezing mid-flight.</summary>
    public bool FsAirlinesClientAutosaveOff { get; set; } = true;

    /// <summary>Check the destination's weather 200 miles out and warn, with nearby alternatives, when it is poor.</summary>
    public bool WarnDestinationWeather { get; set; } = true;

    /// <summary>A message of the client's with a single button (OK) is answered by FSA Companion when nobody has
    /// answered it within a minute: while a message is up the client tracks nothing.</summary>
    public bool FsAirlinesAcknowledgeMessages { get; set; } = true;

    /// <summary>Hide the client's window in the system tray (off the desktop and taskbar, still read and worked as normal).</summary>
    public bool FsAirlinesHideClient { get; set; } = true;
    public int FsAirlinesVaId { get; set; } = 0;
    public string FsAirlinesApiKey { get; set; } = "";
    public string FsAirlinesUsername { get; set; } = "";
    public string FsAirlinesPasswordProtected { get; set; } = "";

    /// <summary>The pilot's SimBrief username: the Flight tab books from (and adds routes from) their latest plan.</summary>
    public string SimBriefUsername { get; set; } = "";

    /// <summary>"ScreenReader" or "SAPI" (Windows speech).</summary>
    public string AnnouncementMode { get; set; } = "ScreenReader";

    /// <summary>The global hotkeys (show the window, speak the status, read ACARS), from any program; their keys below.</summary>
    public bool GlobalHotkeys { get; set; } = true;

    /// <summary>The global hotkeys' modifier keys, one of <see cref="HotkeyChoice.ModifierNames"/>.</summary>
    public string HotkeyModifiers { get; set; } = HotkeyChoice.DefaultModifiers;

    /// <summary>The key that, with <see cref="HotkeyModifiers"/>, shows the window.</summary>
    public string ShowWindowHotkey { get; set; } = HotkeyChoice.DefaultShowKey;

    /// <summary>The key that, with <see cref="HotkeyModifiers"/>, speaks the status.</summary>
    public string StatusHotkey { get; set; } = HotkeyChoice.DefaultStatusKey;

    /// <summary>The key that, with <see cref="HotkeyModifiers"/>, reads the ACARS messages.</summary>
    public string AcarsHotkey { get; set; } = HotkeyChoice.DefaultAcarsKey;


    /// <summary>Say when an ACARS message arrives, by its type only ("ACARS: landing data received"). The messages are
    /// in the In flight view's ACARS list either way.</summary>
    public bool SpeakAcars { get; set; } = true;

    /// <summary>The unit for every weight FSA Companion shows or says: "account" (the FS Airlines account's unit, the
    /// same as the client's pages), "kg" or "lbs".</summary>
    public string WeightUnit { get; set; } = "account";

    /// <summary>Runway lengths and distances: "both" (feet, then metres), "feet" or "metres".</summary>
    public string DistanceUnit { get; set; } = "both";

    /// <summary>Play the ACARS chime when a message arrives that may be worth reading.</summary>
    public bool AcarsSound { get; set; } = true;

    /// <summary>The en-route ACARS schedule updates in cruise: at most one every this many minutes (30 or 60); 0 turns
    /// them off. The schedule report on reaching cruise is sent either way.</summary>
    public int ScheduleUpdateMinutes { get; set; } = 30;

    /// <summary>Quiet on the approach: below this height above the ground, on the way down, news that can wait (other
    /// pilots' flights, airline news, schedule updates, crew-centre messages) is held and said after the landing.
    /// 0 turns it off.</summary>
    public int QuietApproachFt { get; set; } = 5000;

    /// <summary>Check GitHub for a newer release when FSA Companion starts (one anonymous request).</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>At start: where FS Airlines has you, and who leads this week's standings.</summary>
    public bool SpeakWelcome { get; set; } = true;

    /// <summary>The friendly competition, spoken: places climbed and records after a flight, the Monday recap and
    /// who passed you at start (FsaCompetition). Shown on the Flight and Airline tabs either way.</summary>
    public bool SpeakCompetitionNews { get; set; } = true;

    /// <summary>New crew-centre messages (from FS Airlines, managers or other pilots) shown in a window when they
    /// arrive, or spoken when FSA Companion is not in front (FsaMessages; website pages, none of the API).</summary>
    public bool ShowCrewCentreMessages { get; set; } = true;

    /// <summary>Say when another pilot of the airline starts a flight or lands (FS Airlines' public Flight Monitor;
    /// no API calls). The Live flights tab lists them either way.</summary>
    public bool SpeakLiveFlightNotices { get; set; } = true;

    /// <summary>The pilot ticked "Do not show this again" on the new pilot's training welcome.</summary>
    public bool TrainingWelcomeDismissed { get; set; }

    /// <summary>After a report is filed, open the flight debrief (approach, landing, the flight, race the clock, money)
    /// with Share my flight.</summary>
    public bool ShowFlightDebrief { get; set; } = true;

    /// <summary>Pause the simulator when the aircraft upsets from 10,000 feet up (FsaUpsetGuard).</summary>
    public bool PauseOnUpset { get; set; } = true;

    /// <summary>The last month ("2026-11") and year ("2026") whose Wrapped window has been shown; empty before any.</summary>
    public string WrappedMonthShown { get; set; } = "";
    public string WrappedYearShown { get; set; } = "";

    /// <summary>When a scheduled flight is booked from a SimBrief plan and this pilot may edit the schedule, replace the
    /// route's route string and UTC times with the plan's (the website's Edit Route form; everything else stays).</summary>
    public bool UpdateScheduleRoutes { get; set; } = true;

    /// <summary>Suggest a stand the booked aircraft fits at both ends of the flight (StandAdvisor; needs the navigation database).</summary>
    public bool SuggestStands { get; set; } = true;

    /// <summary>Check the suggested stands against VATSIM's live traffic (and VATSIM UK's stand system at UK airports).</summary>
    public bool CheckVatsimStands { get; set; } = true;

    /// <summary>Say which airports have a controller on VATSIM now: when a flight is booked, and in Flight suggestions.</summary>
    public bool ShowVatsimAtc { get; set; } = true;

    /// <summary>Open the briefing room before SimBrief: the weather at both ends at the times the flight is there,
    /// VATSIM events and traffic, the winds on the way, and the extra fuel the airline's dispatchers suggest.</summary>
    public bool BriefingRoom { get; set; } = true;

    /// <summary>The briefing room's "Flying on VATSIM" box as last left; null until the pilot has been asked once.</summary>
    public bool? BriefingOnVatsim { get; set; }

    /// <summary>Optional: a navigation database (the one MSFS Blind Assist builds). Blank = find it automatically.</summary>
    public string NavDatabasePath { get; set; } = "";

    /// <summary>The version that last ran: a newer one starting says it was updated.</summary>
    public string LastRunVersion { get; set; } = "";

    /// <summary>Set once the first run (opening Settings for the sign-in) has happened.</summary>
    public bool FirstRunDone { get; set; } = false;

    public UserSettings Clone() => (UserSettings)MemberwiseClone();
}

public static class SettingsManager
{
    private static readonly object Gate = new();
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static UserSettings Current { get; private set; } = new();

    public static void Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsFile))
                Current = JsonSerializer.Deserialize<UserSettings>(File.ReadAllText(AppPaths.SettingsFile)) ?? new UserSettings();
            FsaCompanion.Services.FsaWeight.Preference = Current.WeightUnit;
            FsaCompanion.Services.FsaDistance.Preference = Current.DistanceUnit;
        }
        catch (Exception ex)
        {
            Log.Warn("Settings", $"settings.json unreadable, using defaults: {ex.Message}");
            // kept beside it: the defaults are saved over settings.json in this same start
            try { File.Copy(AppPaths.SettingsFile, AppPaths.SettingsFile + ".unreadable", overwrite: true); }
            catch (Exception copy) { Log.Warn("Settings", $"could not keep the unreadable settings: {copy.Message}"); }
            Current = new UserSettings();
        }
        Current.FsAirlinesEnabled = true;   // the whole app is FS Airlines support; there is nothing to switch off
    }

    public static void Replace(UserSettings settings)
    {
        Current = settings;
        FsaCompanion.Services.FsaWeight.Preference = settings.WeightUnit;
        FsaCompanion.Services.FsaDistance.Preference = settings.DistanceUnit;
        Save();
    }

    public static void Save()
    {
        // serialized and written under one lock, so two saves at once cannot finish in the wrong order (the older
        // values landing last) or share a temp file
        lock (Gate)
        {
            try
            {
                AtomicFile.Write(AppPaths.SettingsFile, JsonSerializer.Serialize(Current, Options));
            }
            catch (Exception ex)
            {
                Log.Warn("Settings", $"save failed: {ex.Message}");
            }
        }
    }
}
