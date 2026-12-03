using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>Manual: FSA_MSG_FILE=path to a saved Messages page (and a crew-centre page) prints what is parsed.</summary>
public class MessagesCaptureProbe(ITestOutputHelper output)
{
    [Fact]
    public void Parse_a_saved_messages_page()
    {
        string? path = Environment.GetEnvironmentVariable("FSA_MSG_FILE");
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
        string html = File.ReadAllText(path);
        output.WriteLine($"menu unread: {FsaMessages.UnreadCount(html)?.ToString() ?? "no menu"}");
        var all = FsaMessages.Parse(html);
        output.WriteLine($"messages: {all?.Count.ToString() ?? "no list"}, unread {all?.Count(m => m.Unread)}, sent {all?.Count(m => m.Sent)}");
        foreach (var m in all?.Take(40) ?? Enumerable.Empty<FsaMessage>()) output.WriteLine(string.Join(" | ", FsaMessages.Lines(m)));
    }
}
