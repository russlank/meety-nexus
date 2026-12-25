using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Accounts;

/// <summary>Settings under <c>Nexus:Secrets</c>.</summary>
public sealed class SecretOptions
{
    public const string SectionName = "Nexus:Secrets";

    /// <summary>Base64, each at least 32 random bytes. The first signs new tokens and codes; all of them are accepted.
    /// A key that is removed signs out the devices that still use it. Empty entries do not count, so a template can
    /// leave a place for the previous key.</summary>
    public IReadOnlyList<string> SigningKeys { get; set; } = [];

    /// <summary>The keys that count, the one that signs first.</summary>
    internal IEnumerable<string> Keys => SigningKeys.Where(key => !string.IsNullOrWhiteSpace(key));
}

public sealed class SecretOptionsValidator : IValidateOptions<SecretOptions>
{
    public const int MinimumKeyBytes = 32;

    public ValidateOptionsResult Validate(string? name, SecretOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        // The values themselves are never named, also not a wrong one.
        string setting = $"{SecretOptions.SectionName}:{nameof(SecretOptions.SigningKeys)}";
        if (!options.Keys.Any())
        {
            return ValidateOptionsResult.Fail($"{setting} needs a key: 32 random bytes as Base64, for example from \"openssl rand -base64 32\".");
        }

        List<string> failures = [];
        for (int index = 0; index < options.SigningKeys.Count; index++)
        {
            if (!string.IsNullOrWhiteSpace(options.SigningKeys[index]) && Decode(options.SigningKeys[index]) is not { Length: >= MinimumKeyBytes })
            {
                failures.Add($"{setting}:{index} must be at least {MinimumKeyBytes} random bytes as Base64.");
            }
        }

        if (failures.Count == 0 && options.Keys.Select(Decode).OfType<byte[]>().Select(Convert.ToHexString).Distinct().Count() < options.Keys.Count())
        {
            failures.Add($"{setting} names a key twice.");
        }

        return failures.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(failures);
    }

    internal static byte[]? Decode(string? key)
    {
        try
        {
            return string.IsNullOrWhiteSpace(key) ? null : Convert.FromBase64String(key.Trim());
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
