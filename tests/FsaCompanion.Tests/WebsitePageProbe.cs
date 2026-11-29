using System.Reflection;
using System.Text.Json;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>
/// Manual, read-only: FSA_LIVE=1 FSA_PROBE_QUERIES="status=va;status=..." FSA_PROBE_OUT=dir saves those crew-centre
/// pages (the saved sign-in) to files, for working out a page's form. No API calls, nothing posted.
/// </summary>
public class WebsitePageProbe(ITestOutputHelper output)
{
    [Fact]
    public async Task Save_pages()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1" || Environment.GetEnvironmentVariable("FSA_PROBE_QUERIES") is not { Length: > 0 } queries) return;
        string dir = Environment.GetEnvironmentVariable("FSA_PROBE_OUT") ?? Path.GetTempPath();
        Directory.CreateDirectory(dir);
        string app = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FSACompanion");
        var s = JsonDocument.Parse(File.ReadAllText(Path.Combine(app, "settings.json"))).RootElement;
        var web = new FsaWebsite();
        string user = s.GetProperty("FsAirlinesUsername").GetString() ?? "";
        string pw = FsaSecret.Unprotect(s.GetProperty("FsAirlinesPasswordProtected").GetString() ?? "");
        Func<Task<bool>> signIn = () => web.SignInAsync(user, pw);
        int pilot = int.Parse(Environment.GetEnvironmentVariable("FSA_PILOT_ID") ?? "107385");
        var get = typeof(FsaWebsite).GetMethod("GetPageAsync", BindingFlags.NonPublic | BindingFlags.Instance)!;
        int n = 0;
        // FSA_PROBE_PATHS: other website paths (after the crew centre), read with the same signed-in session
        if (Environment.GetEnvironmentVariable("FSA_PROBE_PATHS") is { Length: > 0 } paths)
        {
            await signIn();
            var http = (System.Net.Http.HttpClient)typeof(FsaWebsite).GetField("_http", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(web)!;
            foreach (string path in paths.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                string text = await http.GetStringAsync("https://www.fsairlines.net" + path);
                string file = Path.Combine(dir, $"path{n++}.txt");
                File.WriteAllText(file, text);
                output.WriteLine($"{path} -> {file} ({text.Length} chars)");
            }
            if (queries == "-") return;
        }
        foreach (string q in queries.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var task = (Task<(string? html, string? error)>)get.Invoke(web, new object[] { FsaDefaults.VaId, pilot, q, signIn })!;
            var (html, error) = await task;
            string file = Path.Combine(dir, $"page{n++}.html");
            File.WriteAllText(file, html ?? ("ERROR " + error));
            output.WriteLine($"{q} -> {file} ({html?.Length ?? 0} chars)");
        }
    }
}
