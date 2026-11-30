using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using FsaCompanion.Infrastructure;

namespace FsaCompanion.Services;

/// <summary>
/// What each thread of the FS Airlines client is waiting in, for the freeze log: during a freeze the client is idle
/// (window responding, no CPU, no connection), so the only thing that can say what holds it is where its threads
/// sit. Each thread is suspended for the moment its registers are read (microseconds; the client is idle anyway),
/// then its stack is scanned for return addresses — code addresses that follow a call — named module+offset, so they
/// can be matched to the client's code (FSAirlines.exe is a 32-bit MFC program with Boost threads). It also writes
/// one small minidump per freeze for a debugger. Read-only apart from the brief suspend; every failure is reported
/// as text, never thrown.
/// </summary>
public static class FsaClientStacks
{
    private const int MaxFramesPerThread = 14, StackScanBytes = 16 * 1024, MaxDumpsKept = 5;

    public static string Describe(Process p)
    {
        IntPtr hp = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, p.Id);
        if (hp == IntPtr.Zero) return $"stacks: could not open the client ({Marshal.GetLastWin32Error()})";
        try
        {
            if (!IsWow64Process(hp, out bool wow) || !wow) return "stacks: the client is not a 32-bit program, not read";
            var mods = Modules(hp);
            var parts = new List<string>();
            p.Refresh();
            foreach (ProcessThread t in p.Threads)
            {
                string state = t.ThreadState == System.Diagnostics.ThreadState.Wait ? t.WaitReason.ToString() : t.ThreadState.ToString();
                parts.Add($"[{t.Id} {state}: {ThreadStack(hp, t.Id, mods)}]");
            }
            return "stacks " + string.Join(" ", parts);
        }
        catch (Exception ex) { return $"stacks: {ex.GetType().Name} {ex.Message}"; }
        finally { CloseHandle(hp); }
    }

    /// <summary>A minidump of the client in the dumps folder (the newest five are kept); the path, or why not.</summary>
    public static string Dump(Process p)
    {
        try
        {
            string dir = Path.Combine(AppPaths.DataFolder, "dumps");
            Directory.CreateDirectory(dir);
            foreach (var old in new DirectoryInfo(dir).GetFiles("fsairlines-freeze-*.dmp").OrderByDescending(f => f.CreationTimeUtc).Skip(MaxDumpsKept - 1))
                try { old.Delete(); } catch (IOException) { }
            string path = Path.Combine(dir, $"fsairlines-freeze-{DateTime.Now:yyyyMMdd-HHmmss}.dmp");
            IntPtr hp = OpenProcess(PROCESS_QUERY_INFORMATION | PROCESS_VM_READ, false, p.Id);
            if (hp == IntPtr.Zero) return $"no dump: could not open the client ({Marshal.GetLastWin32Error()})";
            try
            {
                using var fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
                bool ok = MiniDumpWriteDump(hp, (uint)p.Id, fs.SafeFileHandle.DangerousGetHandle(),
                    MiniDumpWithThreadInfo | MiniDumpWithUnloadedModules | MiniDumpWithHandleData, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
                if (!ok) { int err = Marshal.GetLastWin32Error(); fs.Close(); File.Delete(path); return $"no dump ({new Win32Exception(err).Message})"; }
            }
            finally { CloseHandle(hp); }
            return $"dump {path}";
        }
        catch (Exception ex) { return $"no dump ({ex.GetType().Name} {ex.Message})"; }
    }

    private sealed record Mod(string Name, uint Base, uint Size);

    private static string ThreadStack(IntPtr hp, int tid, List<Mod> mods)
    {
        IntPtr ht = OpenThread(THREAD_SUSPEND_RESUME | THREAD_GET_CONTEXT | THREAD_QUERY_INFORMATION, false, tid);
        if (ht == IntPtr.Zero) return $"not opened ({Marshal.GetLastWin32Error()})";
        uint eip, esp;
        byte[] stack = new byte[StackScanBytes];
        int got;
        try
        {
            if (Wow64SuspendThread(ht) == uint.MaxValue) return "not suspended";
            try
            {
                var ctx = new byte[716];
                BitConverter.GetBytes(WOW64_CONTEXT_CONTROL).CopyTo(ctx, 0);
                if (!Wow64GetThreadContext(ht, ctx)) return $"no context ({Marshal.GetLastWin32Error()})";
                eip = BitConverter.ToUInt32(ctx, 0xB8);
                esp = BitConverter.ToUInt32(ctx, 0xC4);
                got = ReadSome(hp, esp, stack);
            }
            finally { ResumeThread(ht); }
        }
        finally { CloseHandle(ht); }

        var frames = new List<string> { "at " + Name(eip, mods) };
        for (int i = 0; i + 4 <= got && frames.Count <= MaxFramesPerThread; i += 4)
        {
            uint v = BitConverter.ToUInt32(stack, i);
            if (Find(v, mods) == null || !FollowsCall(hp, v)) continue;
            frames.Add(Name(v, mods));
        }
        return string.Join(" < ", frames);
    }

    /// <summary>Whether the bytes before <paramref name="addr"/> are a call (E8 rel32, or FF /2 in its usual lengths).</summary>
    private static bool FollowsCall(IntPtr hp, uint addr)
    {
        var b = new byte[7];
        if (ReadSome(hp, addr - 7, b) != 7) return false;
        if (b[2] == 0xE8) return true;                                       // call rel32
        if (b[1] == 0xFF && (b[2] & 0x38) == 0x10) return true;              // call [disp32] / call [reg+disp32]
        if (b[4] == 0xFF && (b[5] & 0x38) == 0x10) return true;              // call [reg+disp8]
        if (b[5] == 0xFF && (b[6] & 0x38) == 0x10) return true;              // call reg / call [reg]
        return false;
    }

    private static Mod? Find(uint a, List<Mod> mods) => mods.FirstOrDefault(m => a >= m.Base && a < m.Base + m.Size);

    private static string Name(uint a, List<Mod> mods) =>
        Find(a, mods) is { } m ? $"{m.Name}+0x{a - m.Base:x}" : $"0x{a:x8}";

    private static int ReadSome(IntPtr hp, uint addr, byte[] buf)
    {
        // a stack read may run off the committed stack: shrink until it reads
        for (int n = buf.Length; n >= 4; n /= 2)
            if (ReadProcessMemory(hp, (IntPtr)addr, buf, n, out IntPtr read) && read.ToInt64() > 0) return (int)read.ToInt64();
        return 0;
    }

    private static List<Mod> Modules(IntPtr hp)
    {
        var list = new List<Mod>();
        var handles = new IntPtr[1024];
        if (!EnumProcessModulesEx(hp, handles, handles.Length * IntPtr.Size, out int needed, LIST_MODULES_32BIT)) return list;
        foreach (var h in handles.Take(Math.Min(handles.Length, needed / IntPtr.Size)))
        {
            var name = new System.Text.StringBuilder(260);
            GetModuleBaseName(hp, h, name, name.Capacity);
            if (GetModuleInformation(hp, h, out ModuleInfo mi, Marshal.SizeOf<ModuleInfo>()))
                list.Add(new Mod(name.ToString(), (uint)mi.BaseOfDll.ToInt64(), mi.SizeOfImage));
        }
        return list;
    }

    private const int PROCESS_QUERY_INFORMATION = 0x0400, PROCESS_VM_READ = 0x0010;
    private const int THREAD_SUSPEND_RESUME = 0x0002, THREAD_GET_CONTEXT = 0x0008, THREAD_QUERY_INFORMATION = 0x0040;
    private const uint WOW64_CONTEXT_CONTROL = 0x00010001;
    private const uint LIST_MODULES_32BIT = 0x01;
    private const uint MiniDumpWithHandleData = 0x4, MiniDumpWithUnloadedModules = 0x20, MiniDumpWithThreadInfo = 0x1000;

    [StructLayout(LayoutKind.Sequential)]
    private struct ModuleInfo { public IntPtr BaseOfDll; public uint SizeOfImage; public IntPtr EntryPoint; }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenThread(int access, bool inherit, int tid);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool IsWow64Process(IntPtr h, out bool wow);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint Wow64SuspendThread(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(IntPtr h);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool Wow64GetThreadContext(IntPtr h, byte[] ctx);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr h, IntPtr addr, byte[] buf, int size, out IntPtr read);
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool EnumProcessModulesEx(IntPtr h, [Out] IntPtr[] mods, int cb, out int needed, uint filter);
    [DllImport("psapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetModuleBaseName(IntPtr h, IntPtr mod, System.Text.StringBuilder name, int size);
    [DllImport("psapi.dll", SetLastError = true)]
    private static extern bool GetModuleInformation(IntPtr h, IntPtr mod, out ModuleInfo info, int cb);
    [DllImport("dbghelp.dll", SetLastError = true)]
    private static extern bool MiniDumpWriteDump(IntPtr proc, uint pid, IntPtr file, uint type, IntPtr exc, IntPtr user, IntPtr cb);
}
