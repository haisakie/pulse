using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Pulse.Core;
using Pulse.Core.Phone;
using Pulse.Ui;

namespace Pulse.Pages;

/// <summary>
/// The Phone card on the Clips page, under the settings: pair a phone (scan the code or type it), see that everything
/// between the phone and Vanta is open (Windows Firewall, the network type), and the phones that are paired.
/// </summary>
public partial class ClipsPage
{
    Border _phoneCard;
    StackPanel _phoneOn, _phoneChecks, _phoneList;
    CheckBox _phoneSwitch;
    Image _qr;
    Border _qrBox;
    TextBlock _qrNote, _typeText, _codeText, _phoneLive;
    WrapPanel _addrChips;
    DispatcherTimer _phoneTimer;
    string _qrFor;
    bool _phoneHooked;

    TextBlock PhoneDim(string text, double top = 6) => new()
    {
        Text = text, FontSize = 12.5, Foreground = (Brush)FindResource("TextDimBrush"), TextWrapping = TextWrapping.Wrap,
        MaxWidth = 620, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, top, 0, 0),
    };

    TextBlock PhoneHead(string text, double top = 0) => new()
    {
        Text = Loc.T(text), FontWeight = FontWeights.SemiBold, FontSize = 14.5, Foreground = (Brush)FindResource("TextBrush"),
        Margin = new Thickness(0, top, 0, 0), TextWrapping = TextWrapping.Wrap,
    };

    /// <summary>Puts the card under the settings card (once).</summary>
    void EnsurePhoneCard()
    {
        if (_phoneCard != null || SettingsCard.Parent is not Panel host) return;
        _phoneCard = BuildPhoneCard();
        host.Children.Insert(host.Children.IndexOf(SettingsCard) + 1, _phoneCard);
        if (!_phoneHooked)
        {
            _phoneHooked = true;
            PhoneService.Changed += () => Dispatcher.BeginInvoke(ShowPhone);
            PhoneService.LibraryChanged += () => Dispatcher.BeginInvoke(LoadLibrary);
            Unloaded += (_, _) => _phoneTimer?.Stop();
        }
    }

    /// <summary>From UpdateStatus: the card shows with the settings.</summary>
    void UpdatePhoneCard()
    {
        if (SettingsCard.Visibility == Visibility.Visible) EnsurePhoneCard();
        if (_phoneCard == null) return;
        _phoneCard.Visibility = SettingsCard.Visibility;
        if (_phoneCard.Visibility == Visibility.Visible) ShowPhone();
        else _phoneTimer?.Stop();
    }

    /// <summary>"Phone" in the side menu: the settings, scrolled to this card.</summary>
    void ScrollToPhone()
    {
        EnsurePhoneCard();
        var card = _phoneCard;
        if (card == null) return;
        Dispatcher.BeginInvoke(() => card.BringIntoView(new Rect(0, -16, card.ActualWidth, card.ActualHeight)), DispatcherPriority.Loaded);
    }

    Border BuildPhoneCard()
    {
        var body = new StackPanel();

        // Title, what it is, and the switch.
        var head = new Grid { Margin = new Thickness(0, 0, 0, 4) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel();
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(new TextBlock { Style = (Style)FindResource("H2"), Text = Loc.T("Phone") });
        line.Children.Add(new Border
        {
            Style = (Style)FindResource("Pill"), Background = (Brush)FindResource("AccentSoftBrush"), Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock { Style = (Style)FindResource("PillText"), Text = Loc.T("New"), Foreground = (Brush)FindResource("TextBrush") },
        });
        left.Children.Add(line);
        left.Children.Add(PhoneDim(Loc.T("Your clips on your phone, and a remote for the replay: save the last 15 seconds to the whole replay, take a screenshot, bookmark a moment or start a long recording, from the couch or with a controller in your hands. Star, rename, download and share clips too."), 6));
        left.Children.Add(PhoneDim(Loc.T("Play on console? Clips and screenshots you save from the PlayStation App, the Xbox app or a Switch to your phone come into Vanta from the phone's Import tab, filed under your console, ready to trim and share."), 4));
        left.Children.Add(PhoneDim(Loc.T("It works over your own Wi-Fi: nothing goes through the internet, and only phones you pair can see your clips."), 4));
        head.Children.Add(left);
        _phoneSwitch = new CheckBox { Style = (Style)FindResource("Switch"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(16, 4, 0, 0) };
        _phoneSwitch.Click += (_, _) =>
        {
            S.PhoneEnabled = _phoneSwitch.IsChecked == true;
            TweakEngine.Save();
            PhoneService.Sync();
            ShowPhone();
        };
        Grid.SetColumn(_phoneSwitch, 1);
        head.Children.Add(_phoneSwitch);
        body.Children.Add(head);

        _phoneOn = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };

        // Pair: the code to scan, and the same code to type.
        var pair = new Grid();
        pair.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        pair.ColumnDefinitions.Add(new ColumnDefinition());
        var qrCol = new StackPanel();
        _qr = new Image { Width = 196, Height = 196, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(_qr, BitmapScalingMode.NearestNeighbor);
        _qrBox = new Border { Background = Brushes.White, CornerRadius = new CornerRadius(18), Padding = new Thickness(10), Child = _qr, HorizontalAlignment = HorizontalAlignment.Left };
        qrCol.Children.Add(_qrBox);
        _qrNote = PhoneDim("", 8);
        _qrNote.HorizontalAlignment = HorizontalAlignment.Center;
        qrCol.Children.Add(_qrNote);
        var newCode = new Button { Style = (Style)FindResource("LinkButton"), Content = Loc.T("New code"), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
        newCode.Click += (_, _) => PhoneService.NewCode();
        qrCol.Children.Add(newCode);
        pair.Children.Add(qrCol);

        var how = new StackPanel { Margin = new Thickness(26, 4, 0, 0) };
        how.Children.Add(PhoneHead("Pair a phone"));
        how.Children.Add(PhoneDim(Loc.T("1. Connect the phone to the same Wi-Fi as this PC."), 10));
        how.Children.Add(PhoneDim(Loc.T("2. Point the phone's camera at the code and open the link."), 4));
        how.Children.Add(PhoneDim(Loc.T("3. That's it: Vanta opens on the phone, paired."), 4));
        how.Children.Add(PhoneHead("No camera? Type it", 18));
        _typeText = PhoneDim("", 6);
        how.Children.Add(_typeText);
        _codeText = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"), FontSize = 26, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 6, 0, 0),
            Foreground = (Brush)FindResource("TextBrush"), Text = "",
        };
        how.Children.Add(_codeText);
        how.Children.Add(PhoneDim(Loc.T("A code works for 10 minutes and pairs one phone, then a new one shows."), 6));
        _addrChips = new WrapPanel { Margin = new Thickness(0, 10, 0, 0) };
        how.Children.Add(_addrChips);
        Grid.SetColumn(how, 1);
        pair.Children.Add(how);
        _phoneOn.Children.Add(pair);

        // Is anything in the way?
        _phoneOn.Children.Add(PhoneHead("Connection", 26));
        _phoneChecks = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        _phoneOn.Children.Add(_phoneChecks);

        // Paired phones.
        var phonesHead = new Grid { Margin = new Thickness(0, 22, 0, 0) };
        phonesHead.Children.Add(PhoneHead("Paired phones"));
        _phoneLive = new TextBlock { FontSize = 12.5, Foreground = (Brush)FindResource("GoodBrush"), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        phonesHead.Children.Add(_phoneLive);
        _phoneOn.Children.Add(phonesHead);
        _phoneList = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        _phoneOn.Children.Add(_phoneList);
        _phoneOn.Children.Add(PhoneDim(Loc.T("Tip: on the phone, use Add to Home Screen and Vanta opens like an app, right on the remote."), 14));

        body.Children.Add(_phoneOn);

        _phoneTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _phoneTimer.Tick += (_, _) => ShowCode();
        return new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0), Padding = new Thickness(24, 20, 24, 22), Child = body, Visibility = Visibility.Collapsed };
    }

    void ShowPhone()
    {
        if (_phoneCard == null) return;
        bool on = S.PhoneEnabled;
        _phoneSwitch.IsChecked = on;
        _phoneOn.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (!on || _phoneCard.Visibility != Visibility.Visible) { _phoneTimer.Stop(); return; }
        if (!_phoneTimer.IsEnabled) _phoneTimer.Start();
        ShowCode();

        // Which address the code points at, when the PC is on more than one network.
        _addrChips.Children.Clear();
        var lans = PhoneService.Lans;
        if (lans.Count > 1)
        {
            _addrChips.Children.Add(new TextBlock { Text = Loc.T("Phone on another network? Pick it:"), FontSize = 12, Foreground = (Brush)FindResource("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            foreach (var l in lans)
            {
                var ip = l.Address.ToString();
                var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = $"{l.Adapter} · {ip}", GroupName = "phone-addr", Margin = new Thickness(0, 3, 6, 3), IsChecked = Equals(PhoneService.Address, l.Address) };
                rb.Checked += (_, _) => PhoneService.SetAddress(ip);
                _addrChips.Children.Add(rb);
            }
        }

        ShowChecks();
        ShowPhones();
    }

    /// <summary>The code and its picture (renewed every 10 minutes and after each pairing).</summary>
    void ShowCode()
    {
        if (_phoneCard == null) return;
        var url = PhoneService.PairUrl;
        if (url != _qrFor)
        {
            _qrFor = url;
            _qr.Source = url != null ? QrImage(url) : null;
        }
        _qrBox.Opacity = url != null ? 1 : 0.2;
        _codeText.Text = url != null ? PhoneService.Code : "";
        _typeText.Text = PhoneService.TypeAddress is { } a ? Loc.F("On the phone, open {0} in the browser and type this code:", "http://" + a) : "";
        var left = PhoneService.CodeExpires - DateTime.UtcNow;
        _qrNote.Text = url == null ? "" : left.TotalSeconds > 0 ? Loc.F("New code in {0}", left.ToString(@"m\:ss")) : "";
        _phoneLive.Text = PhoneService.Connected switch
        {
            0 => "",
            1 => Loc.T("● 1 phone has Vanta open now"),
            int n => Loc.F("● {0} phones have Vanta open now", n),
        };
    }

    UIElement CheckRow(bool ok, string text, string action = null, Action click = null, bool warnOnly = false)
    {
        var g = new Grid { Margin = new Thickness(0, 4, 0, 4) };
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        g.ColumnDefinitions.Add(new ColumnDefinition());
        g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var mark = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 1, 0, 0),
            Background = (Brush)FindResource(ok ? "GoodBrush" : warnOnly ? "TextFaintBrush" : "WarnBrush"),
            Child = new TextBlock { Text = ok ? "✓" : "!", FontSize = 12, FontWeight = FontWeights.Bold, Foreground = Brushes.Black, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        g.Children.Add(mark);
        var t = new TextBlock { Text = text, FontSize = 13, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)FindResource(ok ? "TextDimBrush" : "TextBrush"), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(t, 1);
        g.Children.Add(t);
        if (action != null)
        {
            var b = new Button { Style = (Style)FindResource("GhostButton"), Content = action, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(14, 6, 14, 6) };
            b.Click += (_, _) => click?.Invoke();
            Grid.SetColumn(b, 2);
            g.Children.Add(b);
        }
        return g;
    }

    void ShowChecks()
    {
        _phoneChecks.Children.Clear();
        // 1. Vanta is listening, on a home network.
        if (PhoneService.Problem is { } p) _phoneChecks.Children.Add(CheckRow(false, Loc.T(p)));
        else if (PhoneService.Running) _phoneChecks.Children.Add(CheckRow(true, Loc.F("Vanta is ready for your phone at {0}.", PhoneService.TypeAddress)));
        else _phoneChecks.Children.Add(CheckRow(false, Loc.T("Starting…"), warnOnly: true));

        // 2. Windows Firewall.
        var fw = PhoneService.Firewall;
        if (fw == null) _phoneChecks.Children.Add(CheckRow(false, Loc.T("Checking Windows Firewall…"), warnOnly: true));
        else if (!fw.Known) _phoneChecks.Children.Add(CheckRow(false, Loc.T("Vanta couldn't read Windows Firewall. If the phone can't connect, allow Vanta on private networks in Windows Security."), warnOnly: true));
        else if (fw.FirewallOff) _phoneChecks.Children.Add(CheckRow(true, Loc.T("Windows Firewall is off on this network, so nothing blocks the phone.")));
        else if (fw.Blocked) _phoneChecks.Children.Add(CheckRow(false, Loc.T("A Windows Firewall rule blocks Vanta. This usually comes from a Windows pop-up that was closed with Cancel. Fix removes that rule (only Vanta's) and lets paired phones in."), Loc.T("Fix"), FixFirewall_Click));
        else if (fw.Allowed) _phoneChecks.Children.Add(CheckRow(true, Loc.T("Windows Firewall lets phones in: only to Vanta, only from your home network, only on private networks.")));
        else _phoneChecks.Children.Add(CheckRow(false, Loc.T("Windows Firewall hasn't been told about Vanta yet, so it may block the phone."), Loc.T("Fix"), FixFirewall_Click));

        // 3. Public network: Windows keeps phones out on those.
        if (fw is { Known: true, PublicNetwork: true })
            _phoneChecks.Children.Add(CheckRow(false, Loc.T("Windows treats this network as public, which keeps phones out. If it's your home Wi-Fi, set it to Private in Windows' network settings."), Loc.T("Open settings"), () =>
            {
                try { Process.Start(new ProcessStartInfo("ms-settings:network-status") { UseShellExecute = true }); } catch { }
            }));
        else if (fw is { Known: true }) _phoneChecks.Children.Add(CheckRow(true, Loc.T("This network is set to private, so devices on it can find each other.")));
    }

    async void FixFirewall_Click()
    {
        string msg = await Task.Run(() => PhoneService.FixFirewall());
        if (msg != null) await MainWindow.Instance.Alert("Phone connection", Loc.T(msg));
        ShowPhone();
    }

    void ShowPhones()
    {
        _phoneList.Children.Clear();
        var phones = PhoneService.Devices.OrderByDescending(d => d.LastSeen).ToList();
        if (phones.Count == 0)
        {
            _phoneList.Children.Add(PhoneDim(Loc.T("No phones yet. Scan the code above to pair one."), 2));
            return;
        }
        foreach (var d in phones)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Children.Add(new TextBlock { Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 18, Foreground = (Brush)FindResource("TextDimBrush"), VerticalAlignment = VerticalAlignment.Center });
            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = d.Name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, Foreground = (Brush)FindResource("TextBrush") });
            info.Children.Add(new TextBlock { Text = Loc.F("Paired {0} · last used {1}", d.Added.ToLocalTime().ToString("MMM d", System.Globalization.CultureInfo.CurrentCulture), PhoneAgo(d.LastSeen)), FontSize = 12, Foreground = (Brush)FindResource("TextDimBrush") });
            Grid.SetColumn(info, 1);
            g.Children.Add(info);
            var remove = new Button { Style = (Style)FindResource("LinkButton"), Content = Loc.T("Remove"), VerticalAlignment = VerticalAlignment.Center };
            remove.ToolTip = Loc.T("Signs this phone out. It can pair again with a new code.");
            remove.Click += (_, _) => PhoneService.Remove(d);
            Grid.SetColumn(remove, 2);
            g.Children.Add(remove);
            _phoneList.Children.Add(g);
        }
    }

    static string PhoneAgo(DateTime utc)
    {
        var s = (DateTime.UtcNow - utc).TotalSeconds;
        if (s < 90) return Loc.T("just now");
        if (s < 3600) return Loc.F("{0} min ago", (int)(s / 60));
        if (s < 86400) return Loc.F("{0} h ago", (int)(s / 3600));
        return utc.ToLocalTime().ToString("MMM d", System.Globalization.CultureInfo.CurrentCulture);
    }

    /// <summary>The pairing code as a picture: one pixel per module with the quiet zone, scaled up sharp.</summary>
    static BitmapSource QrImage(string text)
    {
        var m = QrCode.Encode(text);
        int n = m.GetLength(0), q = 4, size = n + q * 2;
        var px = new byte[size * size];
        Array.Fill(px, (byte)255);
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                if (m[y, x]) px[(y + q) * size + x + q] = 0;
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, px, size);
        bmp.Freeze();
        return bmp;
    }
}
