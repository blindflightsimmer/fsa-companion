using System.Diagnostics;
using FsaCompanion.Services;
using Xunit.Abstractions;

namespace FsaCompanion.Tests;

/// <summary>FSA_LIVE=1: reads the stacks of a running 32-bit program (FSAirlines.exe if running, else a 32-bit ping)
/// and writes a minidump, to prove the freeze log's stack reader works before a pilot's freeze depends on it.</summary>
public class ClientStacksLiveProbe(ITestOutputHelper output)
{
    [Fact]
    public void Reads_a_32_bit_programs_stacks()
    {
        if (Environment.GetEnvironmentVariable("FSA_LIVE") != "1") return;
        var client = Process.GetProcessesByName("FSAirlines").FirstOrDefault();
        Process? started = null;
        if (client == null)
        {
            started = Process.Start(new ProcessStartInfo(@"C:\Windows\SysWOW64\ping.exe", "-n 20 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false });
            Thread.Sleep(1500);
            client = started!;
        }
        try
        {
            string s = FsaClientStacks.Describe(client);
            output.WriteLine(s);
            Assert.StartsWith("stacks [", s);
            Assert.Contains("ntdll", s, StringComparison.OrdinalIgnoreCase);
            string d = FsaClientStacks.Dump(client);
            output.WriteLine(d);
            Assert.StartsWith("dump ", d);
            Assert.True(new FileInfo(d[5..]).Length > 10_000);
            File.Delete(d[5..]);
        }
        finally { if (started is { HasExited: false }) started.Kill(); }
    }
}
