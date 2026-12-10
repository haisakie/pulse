namespace Pulse.Core.Phone;

/// <summary>
/// Windows Firewall and the phone companion. Windows blocks phones from reaching a PC until a program is allowed in,
/// and normally asks with a pop-up the first time a program listens. If that pop-up was closed with Cancel, Windows
/// quietly adds a rule that blocks Vanta, and phones can never connect, with no message anywhere. So Vanta handles it
/// itself: one rule that lets phones in only for Vanta, only on its own ports, only from the local network, only on
/// private (home) networks. It's added when the phone companion is turned on and removed when it's turned off.
/// </summary>
public static class PhoneFirewall
{
    public const string RuleName = "Vanta phone companion";
    static string Netsh => Path.Combine(Environment.SystemDirectory, "netsh.exe");

    /// <summary>What stands between a phone and Vanta right now.</summary>
    /// <param name="Known">False when Windows Firewall couldn't be read (the rest is a guess then).</param>
    /// <param name="Allowed">Vanta's own rule is there and on.</param>
    /// <param name="Blocked">A rule blocks Vanta on this network (usually from a firewall pop-up closed with Cancel).</param>
    /// <param name="PublicNetwork">Windows treats the network as public, where phones are kept out of this rule.</param>
    /// <param name="FirewallOff">Windows Firewall is off for this network (nothing to allow).</param>
    public sealed record State(bool Known, bool Allowed, bool Blocked, bool PublicNetwork, bool FirewallOff)
    {
        /// <summary>Phones can reach Vanta.</summary>
        public bool Open => FirewallOff || (Allowed && !Blocked && !PublicNetwork);
    }

    const int InBound = 1, Block = 0, Allow = 1;
    const int ProfileDomain = 1, ProfilePrivate = 2, ProfilePublic = 4;

    /// <summary>Reads Windows Firewall (no admin rights needed to read).</summary>
    public static State Check(string exe)
    {
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type == null) return new State(false, false, false, false, false);
            dynamic policy = Activator.CreateInstance(type)!;
            int current = policy.CurrentProfileTypes;
            bool publicNet = (current & ProfilePublic) != 0 && (current & (ProfilePrivate | ProfileDomain)) == 0;
            bool off = false;
            try
            {
                int active = (current & ProfilePublic) != 0 ? ProfilePublic : (current & ProfilePrivate) != 0 ? ProfilePrivate : ProfileDomain;
                off = !(bool)policy.FirewallEnabled[active];
            }
            catch { }
            bool allowed = false, blocked = false;
            foreach (dynamic rule in policy.Rules)
            {
                try
                {
                    if ((int)rule.Direction != InBound || !(bool)rule.Enabled) continue;
                    string app = rule.ApplicationName;
                    if (!SameExe(app, exe)) continue;
                    int profiles = rule.Profiles;
                    if ((profiles & current) == 0 && profiles != 0x7FFFFFFF) continue;   // not for the network the PC is on
                    int action = rule.Action;
                    if (action == Block) blocked = true;
                    else if (action == Allow && (string)rule.Name == RuleName) allowed = true;
                }
                catch { }
            }
            return new State(true, allowed, blocked, publicNet, off);
        }
        catch { return new State(false, false, false, false, false); }
    }

    internal static bool SameExe(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        try { return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(a)), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch { return string.Equals(a, b, StringComparison.OrdinalIgnoreCase); }
    }

    /// <summary>The netsh command that adds Vanta's rule (exposed for tests).</summary>
    internal static string AddArgs(string exe, int fromPort, int toPort) =>
        $"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP localport={fromPort}-{toPort} " +
        $"remoteip=localsubnet profile=private,domain program=\"{exe}\" enable=yes " +
        "description=\"Lets your paired phone reach Vanta's clips on your home network. Added by Vanta; removed when the phone companion is turned off.\"";

    internal static string DeleteArgs() => $"advfirewall firewall delete rule name=\"{RuleName}\"";

    /// <summary>Adds Vanta's rule (replacing an older one). Needs admin rights. Returns false if Windows refused.</summary>
    public static bool AllowIn(string exe, int fromPort, int toPort)
    {
        if (string.IsNullOrEmpty(exe)) return false;
        Shell.Run(Netsh, DeleteArgs(), 20_000);
        return Shell.Run(Netsh, AddArgs(exe, fromPort, toPort), 20_000).Ok;
    }

    /// <summary>Removes Vanta's rule.</summary>
    public static void Remove()
    {
        try { Shell.Run(Netsh, DeleteArgs(), 20_000); } catch { }
    }

    /// <summary>
    /// Removes the rules that block Vanta from the network (the ones Windows adds when its pop-up is closed with
    /// Cancel), only rules for this very program. Needs admin rights. Returns how many were removed.
    /// </summary>
    public static int RemoveBlocks(string exe)
    {
        int removed = 0;
        try
        {
            var type = Type.GetTypeFromProgID("HNetCfg.FwPolicy2");
            if (type == null) return 0;
            dynamic policy = Activator.CreateInstance(type)!;
            var names = new HashSet<string>();
            var foreign = new HashSet<string>();
            foreach (dynamic rule in policy.Rules)
            {
                try
                {
                    string name = rule.Name;
                    bool ours = SameExe((string)rule.ApplicationName, exe);
                    if (!ours) { foreign.Add(name); continue; }
                    if ((int)rule.Direction == InBound && (int)rule.Action == Block) names.Add(name);
                }
                catch { }
            }
            // Rules are removed by name: never a name another program's rule also has.
            foreach (var n in names.Where(n => !foreign.Contains(n)))
            {
                try
                {
                    // Several rules can share a name (TCP and UDP, each network type): remove them all.
                    for (int i = 0; i < 8; i++) { policy.Rules.Remove(n); removed++; if (!Has(policy, n)) break; }
                }
                catch { }
            }
        }
        catch { }
        return removed;
    }

    static bool Has(dynamic policy, string name)
    {
        try { foreach (dynamic r in policy.Rules) if ((string)r.Name == name) return true; } catch { }
        return false;
    }
}
