using System.Globalization;
using System.Text;
using FsaCompanion.Infrastructure;
using FsaCompanion.Sim;

namespace FsaCompanion.Services;

/// <summary>One second of a flight, as the sim reported it. The last three are null in a recording made before they
/// were kept: the wind where the aircraft is (true degrees it blows from, knots) and the sun's height above the
/// horizon in degrees, worked out from the simulator's own date and time (null when the sim gave none).</summary>
public sealed record FlightSample(DateTime Utc, double Lat, double Lon, double AltFt, double AglFt, double IasKts,
    double GsKts, double VsFpm, double BankDeg, double HeadingTrue, double FlapsPercent, bool GearDown, bool OnGround,
    double G, double PitchDeg, double SimRate, double? WindDirDeg = null, double? WindKts = null, double? SunDeg = null)
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public string ToCsv() => string.Join(",",
        Utc.Ticks.ToString(Inv), Lat.ToString("0.000000", Inv), Lon.ToString("0.000000", Inv), AltFt.ToString("0", Inv),
        AglFt.ToString("0", Inv), IasKts.ToString("0.0", Inv), GsKts.ToString("0.0", Inv), VsFpm.ToString("0", Inv),
        BankDeg.ToString("0.0", Inv), HeadingTrue.ToString("0.0", Inv), FlapsPercent.ToString("0", Inv), GearDown ? "1" : "0",
        OnGround ? "1" : "0", G.ToString("0.00", Inv), PitchDeg.ToString("0.0", Inv), SimRate.ToString("0.##", Inv),
        WindDirDeg?.ToString("0", Inv) ?? "", WindKts?.ToString("0.0", Inv) ?? "", SunDeg?.ToString("0.0", Inv) ?? "");

    public static FlightSample? FromCsv(string line)
    {
        var p = line.Split(',');
        // exactly 16 fields (a recording from before the wind and the sun were kept) or 19: a line half-written before
        // a crash and joined to the next has more, every field shifted
        if ((p.Length != 16 && p.Length != 19) || !long.TryParse(p[0], NumberStyles.Integer, Inv, out long ticks)) return null;
        double D(int i) => double.TryParse(p[i], NumberStyles.Float, Inv, out double v) ? v : 0;
        double? N(int i) => i < p.Length && double.TryParse(p[i], NumberStyles.Float, Inv, out double v) ? v : null;
        return new FlightSample(new DateTime(ticks, DateTimeKind.Utc), D(1), D(2), D(3), D(4), D(5), D(6), D(7), D(8), D(9),
            D(10), p[11] == "1", p[12] == "1", D(13), D(14), D(15), N(16), N(17), N(18));
    }

    public static FlightSample From(SimConnectManager.FsaGuardData d, DateTime utc) =>
        new(utc, d.Latitude, d.Longitude, d.IndicatedAltitudeFt, d.AglFt, d.IasKts, d.GroundSpeedKts, d.VerticalSpeedFpm,
            d.BankDeg, d.HeadingTrueDeg, d.FlapsPercent, d.GearHandle > 0.5, d.OnGround > 0.5, d.GForce, d.PitchDeg, d.SimRate,
            Finite(d.AmbientWindDirDeg) && Finite(d.AmbientWindKts) && d.AmbientWindKts >= 0 ? d.AmbientWindDirDeg : null,
            Finite(d.AmbientWindDirDeg) && Finite(d.AmbientWindKts) && d.AmbientWindKts >= 0 ? d.AmbientWindKts : null,
            // a day of the year of 0 is no date at all (the sim has not said): the sun is then not known
            d.ZuluDayOfYear >= 1 && d.ZuluDayOfYear <= 366 && Finite(d.ZuluSeconds)
                ? LandingConditions.SunElevationDeg((int)d.ZuluDayOfYear, d.ZuluSeconds, d.Latitude, d.Longitude) : null);

    private static bool Finite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
}

/// <summary>
/// The flight debrief's own black box: the sim's figures once a second from "FS Airlines flight started" until the
/// report is uploaded, in memory and in %APPDATA%\FSACompanion\flight_recording.csv (a restart mid-flight keeps the
/// flight so far). The website's black box is only a list of events and its track is a point every 40 miles with no
/// height or speed, so the approach and landing can only be judged from this. Uses the 1 Hz frames the penalty guard
/// already asks for: nothing more is requested from the sim, and nothing from FS Airlines.
/// </summary>
public sealed class FlightRecorder
{
    private readonly string _path;
    private readonly List<FlightSample> _samples = new();
    private StreamWriter? _writer;

    public FlightRecorder(string? folder = null)
    {
        _path = Path.Combine(folder ?? AppPaths.DataFolder, "flight_recording.csv");
        Load();
    }

    /// <summary>The flight so far (or the last flight, until the next one starts).</summary>
    public IReadOnlyList<FlightSample> Samples => _samples;

    /// <summary>Recording, between a flight starting and its report.</summary>
    public bool Recording { get; private set; }

    /// <summary>A new flight: forget the last one and start recording.</summary>
    public void Start()
    {
        Close();
        _finished = false;
        _samples.Clear();
        try
        {
            _writer = new StreamWriter(_path, append: false, Encoding.ASCII) { AutoFlush = false };
        }
        catch (Exception ex) { Log.Warn("recorder", $"start: {ex.Message}"); _writer = null; }
        Recording = true;
    }

    /// <summary>Carry on recording a flight already under way (FSA Companion restarted mid-flight).</summary>
    public void Resume()
    {
        if (Recording) return;
        // what is on file is an earlier flight, not this one's start: begin again rather than join two flights
        // (a flight whose report was filed is marked as over, however recently it ended)
        if (_finished || (_samples.Count > 0 && (DateTime.UtcNow - _samples[^1].Utc).TotalMinutes > 30)) { Start(); return; }
        try
        {
            _writer = new StreamWriter(_path, append: true, Encoding.ASCII) { AutoFlush = false };
            if (EndsMidLine(_path)) _writer.WriteLine();   // a line cut short by a crash: never join the next sample to it
        }
        catch (Exception ex) { Log.Warn("recorder", $"resume: {ex.Message}"); _writer = null; }
        Recording = true;
    }

    /// <summary>The flight is over (report uploaded, or aborted): keep what was recorded, stop adding to it.</summary>
    public void Stop()
    {
        Recording = false;
        Close();
    }

    private const string FinishedMark = "END";
    private bool _finished;

    /// <summary>The flight's report was filed: the recording is complete, and a flight started next (even minutes
    /// later, with FSA Companion restarted in between) is never joined onto it. An aborted flight is only stopped:
    /// Continue Flight carries on the same recording.</summary>
    public void Finish()
    {
        bool was = Recording;
        try { if (was) _writer?.WriteLine(FinishedMark); } catch (Exception ex) { Log.Warn("recorder", $"finish: {ex.Message}"); }
        Stop();
        if (was) _finished = true;
    }

    public void Add(FlightSample s)
    {
        if (!Recording) return;
        // a paused or stalled sim sends the same second again: one sample per second is enough
        if (_samples.Count > 0 && (s.Utc - _samples[^1].Utc).TotalSeconds < 0.5) return;
        _samples.Add(s);
        try
        {
            _writer?.WriteLine(s.ToCsv());
            if (_samples.Count % 30 == 0) _writer?.Flush();
        }
        catch (Exception ex) { Log.Warn("recorder", $"write: {ex.Message}"); Close(); }
    }

    private static bool EndsMidLine(string path)
    {
        using var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        if (f.Length == 0) return false;
        f.Seek(-1, SeekOrigin.End);
        return f.ReadByte() != '\n';
    }

    private void Close()
    {
        try { _writer?.Flush(); _writer?.Dispose(); } catch { }
        _writer = null;
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            foreach (var line in File.ReadLines(_path))
            {
                if (line.Trim() == FinishedMark) { _finished = true; continue; }
                if (FlightSample.FromCsv(line) is { } s) { _samples.Add(s); _finished = false; }
            }
        }
        catch (Exception ex) { Log.Warn("recorder", $"load: {ex.Message}"); }
    }
}
