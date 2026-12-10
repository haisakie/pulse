using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;

namespace Pulse.Core.Pads;

/// <summary>A controller games see (a real virtual one, or a recorder in tests).</summary>
public interface IVirtualPad : IDisposable
{
    void Send(XState s);
    /// <summary>A game asked for rumble: strong (left) and weak (right) motor, 0–255, and the player number Windows gave it (1–4, or 0).</summary>
    event Action<byte, byte, int> Feedback;
}

/// <summary>
/// A virtual Xbox 360 controller, made by the ViGEmBus driver (Nefarius' Virtual Gamepad Emulation; MIT). The driver
/// isn't part of Vanta: the user installs it from its own GitHub page, the same driver DS4Windows uses.
/// </summary>
public sealed class VirtualXbox : IVirtualPad
{
    static readonly object Gate = new();
    static ViGEmClient _client;
    static int _users;

    /// <summary>Is the ViGEmBus driver installed and working? <paramref name="why"/> says what's wrong when not.</summary>
    public static bool DriverReady(out string why)
    {
        try
        {
            lock (Gate)
            {
                if (_client == null) { using var c = new ViGEmClient(); }
            }
            why = null;
            return true;
        }
        catch (Exception ex) when (ex.GetType().Name.Contains("NotFound"))
        {
            why = "The ViGEmBus driver isn't installed.";
            return false;
        }
        catch (Exception ex) when (ex.GetType().Name.Contains("VersionMismatch"))
        {
            why = "The ViGEmBus driver is too old. Install the newest one.";
            return false;
        }
        catch (Exception ex)
        {
            why = "The ViGEmBus driver didn't answer: " + ex.Message;
            return false;
        }
    }

    readonly IXbox360Controller _pad;
    XState _last;
    bool _sentAny;
    public event Action<byte, byte, int> Feedback;

    static readonly (XButton Bit, Xbox360Button Button)[] Map =
    {
        (XButton.Up, Xbox360Button.Up), (XButton.Down, Xbox360Button.Down), (XButton.Left, Xbox360Button.Left), (XButton.Right, Xbox360Button.Right),
        (XButton.Start, Xbox360Button.Start), (XButton.Back, Xbox360Button.Back), (XButton.LS, Xbox360Button.LeftThumb), (XButton.RS, Xbox360Button.RightThumb),
        (XButton.LB, Xbox360Button.LeftShoulder), (XButton.RB, Xbox360Button.RightShoulder), (XButton.Guide, Xbox360Button.Guide),
        (XButton.A, Xbox360Button.A), (XButton.B, Xbox360Button.B), (XButton.X, Xbox360Button.X), (XButton.Y, Xbox360Button.Y),
    };

    public VirtualXbox()
    {
        lock (Gate)
        {
            _client ??= new ViGEmClient();
            _users++;
            try
            {
                _pad = _client.CreateXbox360Controller();
                _pad.AutoSubmitReport = false;
                _pad.FeedbackReceived += (_, e) => { try { Feedback?.Invoke(e.LargeMotor, e.SmallMotor, e.LedNumber + 1); } catch { } };
                _pad.Connect();
            }
            catch
            {
                Release();
                throw;
            }
        }
    }

    public void Send(XState s)
    {
        if (_sentAny && s.Same(_last)) return;
        foreach (var (bit, button) in Map) _pad.SetButtonState(button, (s.Buttons & bit) != 0);
        _pad.SetAxisValue(Xbox360Axis.LeftThumbX, s.LX);
        _pad.SetAxisValue(Xbox360Axis.LeftThumbY, s.LY);
        _pad.SetAxisValue(Xbox360Axis.RightThumbX, s.RX);
        _pad.SetAxisValue(Xbox360Axis.RightThumbY, s.RY);
        _pad.SetSliderValue(Xbox360Slider.LeftTrigger, s.LT);
        _pad.SetSliderValue(Xbox360Slider.RightTrigger, s.RT);
        _pad.SubmitReport();
        _last = s;
        _sentAny = true;
    }

    static void Release()
    {
        if (--_users > 0) return;
        try { _client?.Dispose(); } catch { }
        _client = null;
        _users = 0;
    }

    public void Dispose()
    {
        lock (Gate)
        {
            try { _pad?.Disconnect(); } catch { }
            Release();
        }
    }
}
