namespace Meety.Nexus.IntegrationTests;

/// <summary>Groups of tests that can be switched off with NEXUS_IT_SKIP, a comma-separated list such as
/// <c>crash,load</c>. Switched-off tests are reported as skipped, with the reason.</summary>
public static class TestGroups
{
    /// <summary>The variable that names the groups to skip.</summary>
    public const string Variable = "NEXUS_IT_SKIP";

    /// <summary>The variable that lets PostgreSQL write without waiting for its disk: <c>off</c>.</summary>
    public const string DurableVariable = "NEXUS_IT_POSTGRES_DURABLE";

    /// <summary>PostgreSQL waits until its disk has each commit, as in production, unless NEXUS_IT_POSTGRES_DURABLE is
    /// <c>off</c>: then <c>fsync</c>, <c>synchronous_commit</c> and <c>full_page_writes</c> are off, for speed.</summary>
    public static bool Durable => !string.Equals(Environment.GetEnvironmentVariable(DurableVariable), "off", StringComparison.OrdinalIgnoreCase);

    /// <summary>Tests that crash the shared PostgreSQL. After many tests its recovery can take longer than
    /// the tests wait on a slow disk. Off without durable writes too: a crash then loses commits.</summary>
    public static bool Crash => IsOn("crash") && Durable;

    /// <summary>Tests with many clients at once.</summary>
    public static bool Load => IsOn("load");

    internal static bool IsOn(string group) => !(Environment.GetEnvironmentVariable(Variable) ?? string.Empty)
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Contains(group, StringComparer.OrdinalIgnoreCase);
}
