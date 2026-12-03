namespace FsaCompanion.Services;

/// <summary>
/// Pure: which ATC network the pilot is flying on right now, for the ATIS, runway and traffic messages. Decided
/// afresh on every look, so a flight can start on VATSIM and finish with SayIntentions (or the other way round):
/// <list type="bullet">
/// <item>Seen on VATSIM at the last look and SayIntentions running too: unusual, so the answer does not flip between
/// looks; it stays as it was (SayIntentions when there was none, as before).</item>
/// <item>Seen on VATSIM at the last look: VATSIM.</item>
/// <item>SayIntentions running: SayIntentions, even while VATSIM's "still connected" hold from earlier looks lasts
/// (the last look missed the aircraft, so it has left VATSIM).</item>
/// <item>Neither, but VATSIM held (the aircraft missed once or twice, a lag or a crowded spot): VATSIM.</item>
/// <item>Otherwise none: flying offline.</item>
/// </list>
/// </summary>
public static class FsaAtcNetwork
{
    public const string SayIntentions = "SayIntentions", Vatsim = "VATSIM";

    public static string? Choose(bool sayIntentionsRunning, bool vatsimSeenLastLook, bool vatsimHeld, string? previous)
    {
        if (vatsimSeenLastLook && sayIntentionsRunning) return previous is SayIntentions or Vatsim ? previous : SayIntentions;
        if (vatsimSeenLastLook) return Vatsim;
        if (sayIntentionsRunning) return SayIntentions;
        return vatsimHeld ? Vatsim : null;
    }
}
