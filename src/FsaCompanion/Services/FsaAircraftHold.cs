using System.Globalization;
using System.Net.Http;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>What the Place on hold page offers for one aircraft.</summary>
public enum FsaHoldOffer { None, Hold, Release }

/// <summary>
/// Placing one of the airline's aircraft on hold, and releasing it: the crew centre's "Place on hold" page
/// (status=aircraft_hold&amp;id=N, under an aircraft's Management Options; on a held aircraft the same link is called
/// "Release Hold"). Measured live 2026-12-18 on D-FIBB: opening the page changes nothing. It names the aircraft and
/// holds one form, posted back to the same address, whose only control is a submit: "confirm_hold" ("Confirm to place
/// aircraft on hold") for a free aircraft, "confirm_release" ("Confirm to release aircraft hold") for a held one.
/// Posting it answers "Aircraft on hold" and the fleet export then says "On Hold" — a status of its own, NOT
/// "Mothballed" (that one is undone by a paid maintenance job; a hold is released at once and costs nothing). For an
/// aircraft that is neither (booked, in maintenance, mothballed: EI-RER) there is no form, only "The aircraft status
/// marks its as unavailable".
/// </summary>
public sealed partial class FsaWebsite
{
    /// <summary>What the page offers for this aircraft; its words when it offers nothing.</summary>
    public async Task<(FsaHoldOffer offer, string? error)> HoldOfferAsync(int vaId, int pilotId, int aircraftId, Func<Task<bool>> signIn)
    {
        var (page, error) = await GetPageAsync(vaId, pilotId, HoldQuery(aircraftId), signIn).ConfigureAwait(false);
        if (page == null) return (FsaHoldOffer.None, error);
        var offer = FsaAircraftHoldParser.Offer(page);
        if (offer != FsaHoldOffer.None) return (offer, null);
        if (!IsCrewCentrePage(page)) return (FsaHoldOffer.None, NotCrewCentre);
        return (FsaHoldOffer.None, FsaAircraftHoldParser.Refusal(page));
    }

    /// <summary>The page's confirm button: hold, or release. Call <see cref="HoldOfferAsync"/> first (it signs in and
    /// opens the page the button is posted from). The answer's words are returned; the caller checks the fleet list.</summary>
    public async Task<(bool sent, string message)> SetHoldAsync(int vaId, int pilotId, int aircraftId, bool release, Func<Task<bool>> signIn)
    {
        try
        {
            string html = await PostAsync(CrewUrl(vaId, pilotId, HoldQuery(aircraftId)), release
                ? new Dictionary<string, string> { ["confirm_release"] = "Confirm to release aircraft hold" }
                : new Dictionary<string, string> { ["confirm_hold"] = "Confirm to place aircraft on hold" }).ConfigureAwait(false);
            string words = FsaAircraftTransferParser.MainText(html);
            Log.Info("fsairlines", $"aircraft {(release ? "release hold" : "hold")} {aircraftId}: {words[..Math.Min(400, words.Length)]}");
            return (true, words);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            Log.Warn("fsairlines", $"aircraft hold: {ex.Message}");
            return (false, $"The FS Airlines website did not answer, so it is not known whether the {(release ? "hold was released" : "aircraft was placed on hold")}. Check it on the Fleet tab");
        }
    }

    private static string HoldQuery(int aircraftId) => "status=aircraft_hold&id=" + aircraftId.ToString(CultureInfo.InvariantCulture);
}

/// <summary>Pure: reading the Place on hold page.</summary>
public static class FsaAircraftHoldParser
{
    public static FsaHoldOffer Offer(string html) =>
        HasSubmit(html, "confirm_release") ? FsaHoldOffer.Release : HasSubmit(html, "confirm_hold") ? FsaHoldOffer.Hold : FsaHoldOffer.None;

    private static bool HasSubmit(string html, string name) =>
        html.Contains($"name='{name}'", StringComparison.OrdinalIgnoreCase) || html.Contains($"name=\"{name}\"", StringComparison.OrdinalIgnoreCase);

    /// <summary>Why the page offered nothing, in words for the pilot.</summary>
    public static string Refusal(string html)
    {
        if (html.Contains("marks its as unavailable", StringComparison.OrdinalIgnoreCase) || html.Contains("marks it as unavailable", StringComparison.OrdinalIgnoreCase))
            return "FS Airlines will not place it on hold now: it is booked, in maintenance, being moved, being sold or mothballed";
        return FsaAircraftTransferParser.Problem(html) ?? "FS Airlines did not offer to place this aircraft on hold (your rank may not allow it)";
    }

    /// <summary>The fleet export's "On Hold". The API's status number for it was not measured, so an aircraft known
    /// only from the API never counts as held.</summary>
    public static bool IsOnHold(FsaAircraft a) => a.StatusText.Equals("On Hold", StringComparison.OrdinalIgnoreCase);
}
