using FsaCompanion.Services;

namespace FsaCompanion.Tests;

// The client says "On blocks" at any stop with the parking brake set after landing (a hold on the taxiway, 2026-12-10),
// so the arrival report waits until no engine is burning fuel.
public class FsaOnBlocksTests
{
    [Fact]
    public void Any_running_engine_means_not_on_blocks_yet()
    {
        Assert.True(FsaOnBlocks.AnyEngineRunning(1, 1, 0, 0));
        Assert.True(FsaOnBlocks.AnyEngineRunning(0, 1, 0, 0));
        Assert.True(FsaOnBlocks.AnyEngineRunning(0, 0, 0, 1));   // the fourth engine of a four-engine jet
        Assert.False(FsaOnBlocks.AnyEngineRunning(0, 0, 0, 0));
    }
}
