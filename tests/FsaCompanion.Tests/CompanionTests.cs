using FsaCompanion.NavData;
using FsaCompanion.Sim;

namespace FsaCompanion.Tests;

public class AtcModelTests
{
    [Theory]
    [InlineData("TT:ATCCOM.AC_MODEL_B77W.0.text", "B77W")]
    [InlineData("ATCCOM.AC_MODEL A359.0.text", "A359")]
    [InlineData("a20n", "A20N")]
    [InlineData("Boeing 737-800", "")]
    [InlineData("", "")]
    [InlineData(null, "")]
    public void Extracts_the_icao_type(string? raw, string expected) =>
        Assert.Equal(expected, SimConnectManager.ExtractIcaoFromAtcModel(raw));
}

public class NavDatabaseTests
{
    [Fact]
    public void A_missing_file_answers_nothing_and_never_throws()
    {
        var db = new NavDatabase(Path.Combine(Path.GetTempPath(), "no-such-db-" + Guid.NewGuid() + ".sqlite"));
        Assert.False(db.DatabaseExists);
        Assert.Null(db.GetAirport("EGLL"));
        Assert.Empty(db.GetRunways("EGLL"));
        Assert.Empty(db.GetNearbyAirportICAOs(51.47, -0.46, 50));
    }

    /// <summary>Runs only where MSFS Blind Assist has built a database; checks the SQL against the real schema.</summary>
    [Fact]
    public void Reads_a_real_database_when_there_is_one()
    {
        var db = NavDatabase.Find(null);
        if (db == null) return;
        var egll = db.GetAirport("EGLL");
        if (egll == null) return;   // a database without Heathrow is not this test's business
        Assert.InRange(egll.Latitude, 51.3, 51.6);
        var runways = db.GetRunways("EGLL");
        Assert.Contains(runways, r => r.RunwayID == "27L" && r.Length > 10000 && r.Heading > 260 && r.Heading < 280);
        Assert.Contains(runways, r => r.ILSFreq > 108 && r.ILSFreq < 112);
        Assert.Contains("EGLL", db.GetNearbyAirportICAOs(egll.Latitude, egll.Longitude, 10));
    }
}

public class SettingsTests
{
    [Fact]
    public void Defaults_are_on_and_the_airline_is_the_built_in_one()
    {
        var s = new FsaCompanion.Infrastructure.UserSettings();
        Assert.True(s.FsAirlinesEnabled);
        Assert.True(s.FsAirlinesPenaltyGuard);
        Assert.Equal(0, s.FsAirlinesVaId);
        Assert.Equal("", s.FsAirlinesApiKey);
        Assert.True(s.GlobalHotkeys);
        Assert.Equal(800, s.FsAirlinesHardLandingLimitFpm);   // the airline's rule, on by default
    }

    [Fact]
    public void A_settings_file_from_before_the_hard_landing_rule_gets_the_default()
    {
        var s = System.Text.Json.JsonSerializer.Deserialize<FsaCompanion.Infrastructure.UserSettings>("""{"FsAirlinesPenaltyGuard": false}""")!;
        Assert.Equal(800, s.FsAirlinesHardLandingLimitFpm);
    }
}

public class UpdateCheckerTests
{
    [Theory]
    [InlineData("1.0.3", "1.0.2", true)]
    [InlineData("v1.0.10", "1.0.9", true)]
    [InlineData("1.1", "1.0.9", true)]
    [InlineData("1.0.2", "1.0.2", false)]
    [InlineData("1.0.1", "1.0.2", false)]
    [InlineData("2.0.0-beta", "1.9.0", true)]
    [InlineData("", "1.0.2", false)]
    [InlineData("nonsense", "1.0.2", false)]
    public void Compares_versions_numerically(string latest, string current, bool newer) =>
        Assert.Equal(newer, FsaCompanion.Infrastructure.UpdateChecker.IsNewer(latest, current));
}

public class OcrExplainTests
{
    [Fact]
    public void A_missing_english_recognizer_names_the_fix()
    {
        string s = FsaCompanion.Services.FsaOcr.Explain(FsaCompanion.Services.FsaOcr.OcrProblem.NoLanguage);
        Assert.Contains("English (United States)", s);
        Assert.Contains("Language.OCR~~~en-US~0.0.1.0", s);
        Assert.Equal(s, FsaCompanion.Services.FsaOcr.Explain(FsaCompanion.Services.FsaOcr.OcrProblem.NotEnglish));
    }

    [Fact]
    public void The_key_property_never_throws() => Assert.NotNull(FsaCompanion.Services.FsaDefaults.ApiKey);
}

/// <summary>Manual, LIVE: FSA_LIVE_KEY=1 checks the key built into this build reaches the airline.</summary>
public class BuiltInKeyLiveProbe
{
    [Fact]
    public async Task The_built_in_key_reaches_the_airline()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE_KEY") != "1") return;
        Assert.NotEqual("", FsaCompanion.Services.FsaDefaults.ApiKey);
        var api = new FsaCompanion.Services.FsaApiClient(() => (FsaCompanion.Services.FsaDefaults.VaId, FsaCompanion.Services.FsaDefaults.ApiKey));
        var r = await api.GetAirlineNameAsync();
        Assert.True(r.Ok, r.Explain());
    }
}
