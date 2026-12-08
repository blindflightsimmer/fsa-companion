using System.Text;
using FsaCompanion.Infrastructure;
using FsaCompanion.NavData;
using FsaCompanion.Sim;

namespace FsaCompanion.Services;

/// <summary>
/// Share flight: while the pilot wants it, the flight under way is sent to the pilot's own page on the web
/// (<see cref="FsaShare"/>), which shows it to whoever has the link. The link is made once and kept (share.json in the
/// data folder); it shows the flight being shared now and nothing else. Sharing is asked for each flight and ends with
/// it. None of FS Airlines' allowance; the pilot's name and account are never sent.
/// </summary>
public sealed partial class FsAirlinesService
{
    private static string ShareFile => Path.Combine(AppPaths.DataFolder, "share.json");
    private (string Id, string Key)? _share;
    private string? _sharedFlight;            // the booked flight being shared (its number and airports); null when not sharing
    private bool _shareBusy, _shareFlown, _shareFresh;
    private DateTime _shareSentUtc = DateTime.MinValue;
    private SimConnectManager.FsaGuardData _shareLast;

    /// <summary>True while the flight under way is being shared.</summary>
    public bool Sharing => _sharedFlight != null;

    /// <summary>The pilot's link; null before the first share.</summary>
    public string? ShareLink => _share is { } s ? FsaShare.Link(s.Id) : null;

    private static string ShareKeyOf(FsaBookedFlight b) => $"{b.Number}|{b.Dep}|{b.Arr}".ToUpperInvariant();

    /// <summary>Starts sharing the booked flight. The link, or null with the reason.</summary>
    public async Task<(string? Link, string? Problem)> StartSharingAsync()
    {
        if (Booked is not { } b) return (null, "There is no flight to share.");
        if (LastFrame is not { } f || (DateTime.UtcNow - _lastFrameUtc).TotalSeconds > 30) return (null, "The simulator is not sending the aircraft's position yet. Try again once it is running.");
        if (_share == null && File.Exists(ShareFile))
            try { _share = FsaShare.ParseStart(File.ReadAllText(ShareFile)); } catch (IOException) { }
        if (_share == null)
        {
            try
            {
                using var r = await RealWorldHttp.PostAsync(FsaShare.Site + "/api/start", new StringContent("", Encoding.UTF8, "application/json"));
                if (!r.IsSuccessStatusCode) return (null, $"The sharing service did not answer (HTTP {(int)r.StatusCode}). Try again in a moment.");
                string json = await r.Content.ReadAsStringAsync();
                if (FsaShare.ParseStart(json) is not { } made) return (null, "The sharing service gave no link. Try again in a moment.");
                _share = made;
                AtomicFile.Write(ShareFile, json);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException)
            {
                Log.Info("share", ex.Message);
                return (null, "The sharing service could not be reached. Check the internet connection and try again.");
            }
        }
        _sharedFlight = ShareKeyOf(b);
        _shareFlown = f.OnGround < 0.5;
        _shareFresh = true;
        _shareSentUtc = DateTime.MinValue;
        if (!await SendShareAsync(f, b, ended: false, stopped: false))
        {
            _sharedFlight = null;
            return (null, "The sharing service could not be reached. Check the internet connection and try again.");
        }
        Log.Info("share", "sharing started");
        return (ShareLink, null);
    }

    /// <summary>The pilot stops sharing: the page says so.</summary>
    public async Task StopSharingAsync()
    {
        if (_sharedFlight == null) return;
        _sharedFlight = null;
        if (Booked is { } b) await SendShareAsync(_shareLast, b, ended: false, stopped: true);
    }

    /// <summary>Every frame: the next update when it is due; the end of the flight ends the sharing.</summary>
    private void StepShare(SimConnectManager.FsaGuardData f)
    {
        if (_sharedFlight == null) return;
        var b = Booked;
        if (b == null || ShareKeyOf(b) != _sharedFlight)
        {
            // the flight was reported (or cancelled): the page keeps its last position and says it has ended
            var was = _shareLastBooked;
            _sharedFlight = null;
            if (was != null) _ = SendShareAsync(_shareLast, was, ended: true, stopped: false);
            return;
        }
        _shareLastBooked = b;
        _shareLast = f;
        if (f.OnGround < 0.5) _shareFlown = true;
        if (_shareBusy || DateTime.UtcNow - _shareSentUtc < FsaShare.Interval(f.OnGround > 0.5, f.GroundSpeedKts, f.AglFt)) return;
        _ = SendShareAsync(f, b, ended: false, stopped: false);
    }

    private FsaBookedFlight? _shareLastBooked;

    private async Task<bool> SendShareAsync(SimConnectManager.FsaGuardData f, FsaBookedFlight b, bool ended, bool stopped)
    {
        if (_share is not { } share) return false;
        if (_shareBusy && !ended && !stopped) return false;
        _shareBusy = true;
        _shareSentUtc = DateTime.UtcNow;
        try
        {
            var db = Airports;
            string dest = CurrentDestination(b);
            bool fresh = _shareFresh, flown = _shareFlown;
            string type = b.Aircraft is { } a ? TypeName(a) : "";
            string body = await Task.Run(() =>
            {
                Airport? dep = db?.GetAirport(b.Dep), arr = db?.GetAirport(dest);
                double? toGo = arr == null ? null : FsaPenaltyGuard.DistanceNm(f.Latitude, f.Longitude, arr.Latitude, arr.Longitude);
                double? total = dep == null || arr == null ? null : FsaPenaltyGuard.DistanceNm(dep.Latitude, dep.Longitude, arr.Latitude, arr.Longitude);
                string where = "";
                try
                {
                    var world = WorldPlaces.Default;
                    where = world != null ? world.Describe(f.Latitude, f.Longitude, db?.NearestAirport(f.Latitude, f.Longitude, 5, 3000))
                        : db != null ? FsaLiveFlights.WhereFromAirports(f.Latitude, f.Longitude, (la, lo, r) => db.NearestAirport(la, lo, r, 5000)) : "";
                }
                catch (Exception ex) { Log.Info("share", "where: " + ex.Message); }
                string Name(Airport? x, string code) => x == null || string.IsNullOrWhiteSpace(x.Name) ? "" : FsaLiveFlights.Speakable(x.Name.Trim());
                return FsaShare.Json(new FsaShare.State(b.Number, type, b.Dep.ToUpperInvariant(), Name(dep, b.Dep), dest.ToUpperInvariant(), Name(arr, dest),
                    dep?.Latitude, dep?.Longitude, arr?.Latitude, arr?.Longitude, f.Latitude, f.Longitude, f.IndicatedAltitudeFt, f.GroundSpeedKts,
                    f.HeadingTrueDeg, f.VerticalSpeedFpm, toGo, total, f.OnGround > 0.5, flown, where, ended, stopped, fresh));
            });
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{FsaShare.Site}/api/update/{share.Id}") { Content = new StringContent(body, Encoding.UTF8, "application/json") };
            req.Headers.Add("X-Key", share.Key);
            using var r = await RealWorldHttp.SendAsync(req);
            if (r.IsSuccessStatusCode) { _shareFresh = false; return true; }
            Log.Info("share", $"update: HTTP {(int)r.StatusCode}");
            return false;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or InvalidOperationException)
        {
            Log.Info("share", "update: " + ex.Message);
            return false;
        }
        finally { _shareBusy = false; }
    }
}
