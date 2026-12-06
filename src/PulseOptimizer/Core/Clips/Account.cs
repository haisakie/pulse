using System.Net.Http;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace Pulse.Core.Clips;

/// <summary>The signed-in Vanta account (from Discord).</summary>
public sealed record AccountUser(string Username, string Name, string Avatar, string Profile);

/// <summary>
/// Vanta accounts: "Sign in with Discord" through Vanta's clip server. Signing in opens Discord's approve page in the
/// browser; the app waits for the server to say it's done (no port opened on this PC). The session it gets is kept
/// encrypted for this Windows user (DPAPI) in Vanta's settings. Signed in, every link you share goes on your public
/// profile. Signing out or deleting the account is one click; deleting removes it from the server too.
/// </summary>
public static class Account
{
    static ClipSettings S => TweakEngine.State.Clips;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };
    static Account() => Http.DefaultRequestHeaders.UserAgent.ParseAdd($"Vanta/{Ffmpeg.AppVersion}");

    public static AccountUser User { get; private set; }
    public static event Action Changed;
    public static bool SignedIn => !string.IsNullOrEmpty(Session);

    /// <summary>The session, decrypted (null when signed out).</summary>
    internal static string Session
    {
        get
        {
            var enc = S?.AccountSession;
            if (string.IsNullOrEmpty(enc)) return null;
            try { return System.Text.Encoding.UTF8.GetString(Unprotect(Convert.FromBase64String(enc))); }
            catch { return null; }
        }
        set
        {
            S.AccountSession = value == null ? "" : Convert.ToBase64String(Protect(System.Text.Encoding.UTF8.GetBytes(value)));
            TweakEngine.Save();
        }
    }

    /// <summary>Adds "Authorization: Session …" when signed in.</summary>
    internal static void Authorize(HttpRequestMessage req)
    {
        if (Session is { } s) req.Headers.TryAddWithoutValidation("Authorization", "Session " + s);
    }

    /// <summary>A sign-in code: long and random, so nobody else can pick up the session.</summary>
    internal static string NewCode() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Opens Discord in the browser and waits (up to 5 minutes) for the sign-in. Null when it worked, else why not.</summary>
    public static async Task<string> SignIn(CancellationToken ct)
    {
        var code = NewCode();
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo($"{ClipLinks.Server}/auth/discord/start?n={code}") { UseShellExecute = true }); }
        catch { return "Couldn't open your browser."; }
        var until = DateTime.UtcNow.AddMinutes(5);
        while (DateTime.UtcNow < until)
        {
            await Task.Delay(2000, ct);
            try
            {
                using var doc = JsonDocument.Parse(await Http.GetStringAsync($"{ClipLinks.Server}/api/auth/poll?n={code}", ct));
                var root = doc.RootElement;
                if (root.TryGetProperty("expired", out _)) return "The sign-in expired. Try again.";
                if (root.TryGetProperty("session", out var s) && s.GetString() is { Length: > 0 } session)
                {
                    Session = session;
                    await Refresh(ct);
                    return null;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch { /* offline for a moment: keep waiting */ }
        }
        return "The sign-in took too long. Try again.";
    }

    /// <summary>Reads who's signed in from the server (signs out here if the server no longer knows the session).</summary>
    public static async Task Refresh(CancellationToken ct = default)
    {
        if (!SignedIn) { SetUser(null); return; }
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"{ClipLinks.Server}/api/me");
            Authorize(req);
            using var res = await Http.SendAsync(req, ct);
            if (res.StatusCode == System.Net.HttpStatusCode.Unauthorized) { Session = null; SetUser(null); return; }
            if (!res.IsSuccessStatusCode) return;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            var u = doc.RootElement.GetProperty("user");
            SetUser(new AccountUser(u.GetProperty("username").GetString(), u.GetProperty("name").GetString(), u.GetProperty("avatar").GetString(), u.GetProperty("profile").GetString()));
        }
        catch { }
    }

    public static async Task SignOut()
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{ClipLinks.Server}/api/me/signout");
            Authorize(req);
            using var _ = await Http.SendAsync(req);
        }
        catch { }
        Session = null;
        SetUser(null);
    }

    /// <summary>Deletes the account on the server (profile and list of shared clips). Null when it worked.</summary>
    public static async Task<string> DeleteAccount()
    {
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Delete, $"{ClipLinks.Server}/api/me");
            Authorize(req);
            using var res = await Http.SendAsync(req);
            if (!res.IsSuccessStatusCode && res.StatusCode != System.Net.HttpStatusCode.Unauthorized) return "The server didn't delete it. Try again in a minute.";
        }
        catch { return "Couldn't reach the server. Check your connection."; }
        Session = null;
        SetUser(null);
        return null;
    }

    static void SetUser(AccountUser u)
    {
        User = u;
        try { Changed?.Invoke(); } catch { }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DATA_BLOB { public int cbData; public IntPtr pbData; }
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptProtectData(ref DATA_BLOB pDataIn, string szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);
    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool CryptUnprotectData(ref DATA_BLOB pDataIn, IntPtr szDataDescr, IntPtr pOptionalEntropy, IntPtr pvReserved, IntPtr pPromptStruct, int dwFlags, ref DATA_BLOB pDataOut);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr hMem);
    const int CRYPTPROTECT_UI_FORBIDDEN = 0x1;

    /// <summary>Windows' DPAPI: only this Windows user on this PC can read it back.</summary>
    internal static byte[] Protect(byte[] data) => Crypt(data, true);
    internal static byte[] Unprotect(byte[] data) => Crypt(data, false);

    static byte[] Crypt(byte[] data, bool protect)
    {
        var input = new DATA_BLOB { cbData = data.Length, pbData = Marshal.AllocHGlobal(Math.Max(1, data.Length)) };
        var output = new DATA_BLOB();
        try
        {
            Marshal.Copy(data, 0, input.pbData, data.Length);
            bool ok = protect
                ? CryptProtectData(ref input, "Vanta", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output)
                : CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, ref output);
            if (!ok) throw new CryptographicException(Marshal.GetLastWin32Error());
            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            Marshal.FreeHGlobal(input.pbData);
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
        }
    }
}
