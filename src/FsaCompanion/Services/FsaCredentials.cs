using System.Runtime.InteropServices;
using System.Text;

namespace FsaCompanion.Services;

/// <summary>
/// The airline FSA Companion talks to by default: BVI virtual (47011), with its developer key. The owner of the
/// airline chose to ship it (2026-11-27): the key alone only READS the airline's data — booking, cancelling or moving a pilot
/// also needs that pilot's own FS Airlines sign-in — and it can be revoked and replaced on the website at any time
/// (the Settings field overrides it, so a new key needs no new build). A developer key is not locked to one IP
/// address, which is why it is not the "website" kind.
/// </summary>
public static class FsaDefaults
{
    public const int VaId = 47011;
    public const string AirlineName = "BVI virtual";
    /// <summary>
    /// BVI virtual's developer key. It is NOT in the source: the release build adds it from the repository secret
    /// FSA_API_KEY (and a local build from the untracked file fsa_api_key.txt beside the solution) as assembly
    /// metadata. Empty in a build made without it — the pilot then enters a key in Settings.
    /// </summary>
    public static string ApiKey { get; } =
        typeof(FsaDefaults).Assembly.GetCustomAttributes(typeof(System.Reflection.AssemblyMetadataAttribute), false)
            .OfType<System.Reflection.AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "FsaApiKey")?.Value ?? "";
}

/// <summary>
/// Windows DPAPI (CurrentUser) through crypt32 directly, so a password in settings.json is readable only by the
/// same Windows account — and BA needs no extra package. Base64 of the protected bytes is what gets stored.
/// </summary>
public static class FsaSecret
{
    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob { public int cbData; public IntPtr pbData; }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(ref DataBlob pDataIn, string? szDataDescr, IntPtr pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(ref DataBlob pDataIn, IntPtr ppszDataDescr, IntPtr pOptionalEntropy,
        IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DataBlob pDataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr hMem);

    private const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    public static string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain)) return "";
        byte[] bytes = Encoding.UTF8.GetBytes(plain);
        var output = Transform(bytes, protect: true);
        return output == null ? "" : Convert.ToBase64String(output);
    }

    public static string Unprotect(string stored)
    {
        if (string.IsNullOrEmpty(stored)) return "";
        try
        {
            var output = Transform(Convert.FromBase64String(stored), protect: false);
            return output == null ? "" : Encoding.UTF8.GetString(output);
        }
        catch (FormatException) { return ""; }
    }

    private static byte[]? Transform(byte[] input, bool protect)
    {
        var inBlob = new DataBlob { cbData = input.Length, pbData = Marshal.AllocHGlobal(input.Length) };
        var outBlob = new DataBlob();
        try
        {
            Marshal.Copy(input, 0, inBlob.pbData, input.Length);
            bool ok = protect
                ? CryptProtectData(ref inBlob, "FSA Companion", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref outBlob)
                : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref outBlob);
            if (!ok || outBlob.pbData == IntPtr.Zero) return null;
            var result = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }
}
