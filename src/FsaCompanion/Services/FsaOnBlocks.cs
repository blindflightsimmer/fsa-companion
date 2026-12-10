namespace FsaCompanion.Services;

/// <summary>Pure: when the aircraft is really on blocks. The FS Airlines client says "On blocks" at any stop with the
/// parking brake set after landing, a hold on the taxiway included, so the arrival report also waits for the engines.</summary>
public static class FsaOnBlocks
{
    /// <summary>Any of the four engine combustion flags set (an engine the aircraft does not have reads 0).</summary>
    public static bool AnyEngineRunning(double e1, double e2, double e3, double e4) =>
        e1 > 0.5 || e2 > 0.5 || e3 > 0.5 || e4 > 0.5;
}
