namespace FsaCompanion.Services;

/// <summary>
/// Pure: whether the aircraft has really reached cruise, and when it has really started down, judged from the
/// simulator rather than the FS Airlines client. The client's phases are unreliable: it calls an early level-off
/// (the SID's initial altitude, an ATC hold-down) "Cruise", and flips between Climb, Cruise and Descent every few
/// seconds when roughly level. Altitudes are pressure altitude (the flight-level scale).
/// <para>
/// Cruise: level (within 300 feet for 60 seconds) within 1,000 feet of, or above, the SimBrief plan's initial
/// cruise altitude. Held lower than planned (ATC), or with no plan: level for 8 minutes, above 10,000 feet or, on a
/// flight that never climbs that high, above 3,000. Once reached it stays reached (step climbs, level changes).
/// </para>
/// <para>
/// Descending: 3,000 feet below the highest level held in cruise and still going down; with no cruise found, 4,000
/// feet below the highest altitude reached, once that was at least 8,000.
/// </para>
/// </summary>
public sealed class FsaCruiseDetector
{
    public const double LevelBandFt = 300, PlanMarginFt = 1000;
    public static readonly TimeSpan LevelAtPlan = TimeSpan.FromSeconds(60), LevelElsewhere = TimeSpan.FromMinutes(8);

    private readonly List<(DateTime at, double ft)> _recent = new();
    private double _maxFt, _cruiseFt;

    public bool CruiseReached { get; private set; }
    public DateTime? CruiseReachedUtc { get; private set; }
    public bool Descending { get; private set; }

    /// <summary>In cruise now: reached and not yet on the way down.</summary>
    public bool InCruise => CruiseReached && !Descending;

    public void Reset()
    {
        _recent.Clear();
        _maxFt = _cruiseFt = 0;
        CruiseReached = Descending = false;
        CruiseReachedUtc = null;
    }

    /// <summary>What a restart must not lose: whether cruise was reached, the level held, the highest altitude and
    /// whether the aircraft is on the way down (the recent samples are not kept; they refill in a minute).</summary>
    public (bool Reached, bool Descending, double CruiseFt, double MaxFt) State => (CruiseReached, Descending, _cruiseFt, _maxFt);

    /// <summary>After a restart mid-flight: carries on from the saved state, so a level-off in the descent is not
    /// taken for "cruise reached" a second time and the arrival messages still come.</summary>
    public void Restore(bool reached, bool descending, double cruiseFt, double maxFt, DateTime utc)
    {
        if (CruiseReached || !reached && !descending && maxFt <= _maxFt) return;   // never backwards
        CruiseReached = reached;
        if (reached) CruiseReachedUtc ??= utc;
        Descending = descending;
        _cruiseFt = Math.Max(_cruiseFt, cruiseFt);
        _maxFt = Math.Max(_maxFt, maxFt);
    }

    /// <summary>One sample. Returns true on the sample cruise is first reached.</summary>
    public bool Step(DateTime utc, double pressureAltitudeFt, bool onGround, int? plannedCruiseFt)
    {
        if (onGround) { _recent.Clear(); return false; }
        _maxFt = Math.Max(_maxFt, pressureAltitudeFt);
        _recent.Add((utc, pressureAltitudeFt));
        _recent.RemoveAll(s => utc - s.at > LevelElsewhere + TimeSpan.FromSeconds(10));
        bool first = false;
        if (!CruiseReached)
        {
            bool atPlan = plannedCruiseFt is int p && p > 0 && pressureAltitudeFt >= p - PlanMarginFt;
            double floor = _maxFt >= 10_000 ? 10_000 : 3_000;
            if (atPlan && LevelFor(utc, LevelAtPlan) || pressureAltitudeFt >= floor && LevelFor(utc, LevelElsewhere))
            {
                CruiseReached = first = true;
                CruiseReachedUtc = utc;
            }
        }
        if (CruiseReached && !Descending && LevelFor(utc, LevelAtPlan)) _cruiseFt = Math.Max(_cruiseFt, pressureAltitudeFt);
        // back up at the cruise level and level there: that was a level change on the way (a plan or ATC that goes
        // down and up again across a boundary), not the descent. Left set, every later step climb was lost
        if (Descending && CruiseReached && _cruiseFt > 0 && pressureAltitudeFt >= _cruiseFt - PlanMarginFt && LevelFor(utc, LevelAtPlan))
            Descending = false;
        if (!Descending)
        {
            bool goingDown = _recent.Count >= 2 && _recent[^1].ft < _recent[Math.Max(0, _recent.Count - 6)].ft;
            Descending = goingDown && (CruiseReached ? pressureAltitudeFt <= Math.Max(_cruiseFt, 0) - 3000
                                                     : _maxFt >= 8000 && pressureAltitudeFt <= _maxFt - 4000);
        }
        return first;
    }

    /// <summary>The samples cover at least this long and stay within the level band.</summary>
    private bool LevelFor(DateTime utc, TimeSpan span)
    {
        if (_recent.Count < 2 || utc - _recent[0].at < span) return false;
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var (at, ft) in _recent)
        {
            if (utc - at > span) continue;
            lo = Math.Min(lo, ft);
            hi = Math.Max(hi, ft);
        }
        return hi - lo <= LevelBandFt;
    }
}
