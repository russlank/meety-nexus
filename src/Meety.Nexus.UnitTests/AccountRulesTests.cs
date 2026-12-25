using System.Net;
using Meety.Nexus.Server.Accounts;
using Meety.Nexus.Server.ClientApi;
using Meety.Nexus.Server.Hosting;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.UnitTests;

public sealed class AccountRulesTests
{
    [Theory]
    [InlineData("alice", "alice")]
    [InlineData("A.b-C_9", "a.b-c_9")]
    [InlineData("a", null)]
    [InlineData(".alice", null)]
    [InlineData("alice\n", null)]
    [InlineData("ålice", null)]
    [InlineData("a23456789012345678901234567890123", null)]
    public void LoginName_IsSimple_AndIgnoresCase(string input, string? expected) => Assert.Equal(expected, Names.LoginKey(input));

    [Theory]
    [InlineData("  Åsa 👩‍💻 ", "Åsa 👩‍💻")]
    [InlineData("Åsa", "Åsa")]
    [InlineData(" ", null)]
    [InlineData("a‮b", null)]
    [InlineData("a​b", null)]
    [InlineData("a\tb", null)]
    [InlineData("a�b", null)]
    public void Name_IsTrimmed_AndRefusedWithInvisibleCharacters(string input, string? expected) => Assert.Equal(expected, Names.Clean(input));

    [Fact]
    public void Name_HasAtMost64Characters()
    {
        Assert.NotNull(Names.Clean(new string('a', 64)));
        Assert.Null(Names.Clean(new string('a', 65)));
        Assert.NotNull(Names.Clean(string.Concat(Enumerable.Repeat("😀", 64))));
        Assert.Null(Names.Clean("a\uD83D"));
    }

    [Theory]
    [InlineData("https://nexus.example.com", "https://nexus.example.com")]
    [InlineData("https://Nexus.Example.com:443/", "https://nexus.example.com")]
    [InlineData("https://nexus.example.com:8443", "https://nexus.example.com:8443")]
    [InlineData("https://åsa.example", "https://xn--sa-xia.example")]
    [InlineData("http://127.0.0.1:5183", "http://127.0.0.1:5183")]
    [InlineData("http://[::1]:5183", "http://[::1]:5183")]
    [InlineData("http://nexus.example.com", null)]
    [InlineData("https://nexus.example.com/path", null)]
    [InlineData("https://user@nexus.example.com", null)]
    [InlineData("nexus.example.com", null)]
    [InlineData("", null)]
    public void PublicBaseUrl_IsAnOriginAsBrowsersWriteIt(string setting, string? expected)
    {
        NexusOptions options = new() { PublicBaseUrl = setting };
        ValidateOptionsResult result = new NexusOptionsValidator().Validate(null, options);
        Assert.Equal(expected is not null, result.Succeeded);
        if (expected is not null)
        {
            Assert.Equal(expected, new PublicAddress(Options.Create(options)).Origin);
        }
    }

    [Fact]
    public void Limits_CountAHomeNetworkOnce()
    {
        static string Network(string address) => RequestLimits.Network(IPAddress.Parse(address));
        Assert.Equal(Network("2001:db8:1:2::1"), Network("2001:db8:1:2:ffff::9"));
        Assert.NotEqual(Network("2001:db8:1:2::1"), Network("2001:db8:1:3::1"));
        Assert.Equal(Network("192.0.2.1"), Network("::ffff:192.0.2.1"));
        Assert.NotEqual(Network("192.0.2.1"), Network("192.0.2.2"));
    }
}
