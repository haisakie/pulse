namespace Pulse.Core.Audio;

/// <summary>
/// Runs Windows sound (Core Audio) calls on a single-threaded apartment thread. Called from a background worker,
/// the same calls came back empty on some PCs (the device and app lists stayed blank); on an STA thread, like the
/// window thread where the Clips page's microphone list always worked, they don't.
/// </summary>
internal static class Sta
{
    public static T Run<T>(Func<T> work, int timeoutMs = 5000)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return work();
        T result = default;
        Exception error = null;
        var t = new Thread(() => { try { result = work(); } catch (Exception ex) { error = ex; } }) { IsBackground = true, Name = "Vanta sound devices" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        if (!t.Join(timeoutMs)) throw new TimeoutException("Windows took too long to answer about sound devices.");
        if (error != null) throw error;
        return result;
    }
}
