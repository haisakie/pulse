using Pulse.Core.Clips;
using Xunit;

namespace PulseOptimizer.Tests;

public class AccountTests
{
    [Fact]
    public void The_session_is_kept_encrypted_for_this_windows_user()
    {
        var secret = System.Text.Encoding.UTF8.GetBytes("0123456789abcdef");
        var enc = Account.Protect(secret);
        Assert.NotEqual(secret, enc);
        Assert.Equal(secret, Account.Unprotect(enc));
    }

    [Fact]
    public void Sign_in_codes_are_long_random_and_url_safe()
    {
        var a = Account.NewCode();
        Assert.Matches("^[A-Za-z0-9_-]{43}$", a);
        Assert.NotEqual(a, Account.NewCode());
    }
}
