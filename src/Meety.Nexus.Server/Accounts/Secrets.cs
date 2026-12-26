using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Meety.Nexus.Server.Diagnostics;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.Server.Accounts;

/// <summary>What a secret admits; a secret of one kind is never accepted as another.</summary>
public enum SecretPurpose
{
    Device,
    AdminSession,
    Enrolment,
    Invitation,
    Email,
    AdminSetup,

    /// <summary>The address of an incoming webhook. Never untagged, and never replaced: other programs keep it.</summary>
    Webhook,

    /// <summary>A guest link of a huddle. Never untagged: it came after signing.</summary>
    HuddleGuest,
}

/// <summary>A token that may be what the database knows.</summary>
/// <param name="Hash">Of the token as it is to be stored.</param>
/// <param name="Former">Of the token as it was presented, if it is to be replaced; the database may still know that one.</param>
/// <param name="Replacement">The token to use from now on, if the presented one is untagged or signed with an older key.</param>
/// <param name="KeyId">Of the key that signs the token stored.</param>
public sealed record TokenCheck(byte[] Hash, byte[]? Former, string? Replacement, string KeyId);

/// <summary>Issues and checks every secret that the server keeps in its database: tokens of devices and administrator
/// sessions, and the codes people type. Each carries a tag made with the configured keys (HMAC-SHA-256 over its purpose
/// and its random part), so a forged or guessed secret is refused here, in memory, before any database work. Only hashes
/// of secrets are stored; the database stays the authority on revocation, expiry and use.</summary>
public sealed class Secrets
{
    /// <summary>32 characters without I, L, O and U, so 5 bits each.</summary>
    private const string CodeCharacters = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>60 random bits.</summary>
    private const int CodeRandomLength = 12;

    /// <summary>20 bits of tag.</summary>
    private const int CodeTagLength = 4;

    private const int RandomBytes = 32;
    private const int TagBytes = 16;

    /// <summary>Base64url of the random part: what a program sends when it chooses its token.</summary>
    public const int RandomPartLength = 43;

    /// <summary>Base64url of the random part and the tag.</summary>
    public const int TokenLength = 64;

    private readonly IReadOnlyList<SigningKey> _keys;

    public Secrets(IOptions<SecretOptions> options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _keys = [.. options.Value.Keys.Select(key => new SigningKey(SecretOptionsValidator.Decode(key)
            ?? throw new OptionsValidationException(SecretOptions.SectionName, typeof(SecretOptions), ["A signing key is not Base64."])))];
        if (_keys.Count == 0)
        {
            throw new OptionsValidationException(SecretOptions.SectionName, typeof(SecretOptions), ["A signing key is required."]);
        }
    }

    /// <summary>Tokens and codes without a tag, from before signing, are still accepted when the database knows them, and
    /// tokens are then replaced. The next minor release refuses them by their form.</summary>
    public static bool AcceptsUntagged => true;

    /// <summary>Of the key that signs: the same for the same key, and says nothing about it.</summary>
    public string CurrentKeyId => _keys[0].Id;

    /// <summary>256 random bits with a tag, as 64 characters.</summary>
    public string NewToken(SecretPurpose purpose) => Token(purpose, RandomNumberGenerator.GetBytes(RandomBytes), _keys[0]);

    /// <summary>The whole token for a random part that a program chose: the same for the same part, as long as the key
    /// stays.</summary>
    /// <returns><c>null</c> if it is no random part: 32 bytes as Base64url.</returns>
    public string? CompleteToken(SecretPurpose purpose, string? randomPart) =>
        randomPart is { Length: RandomPartLength } && Base64Url.IsValid(randomPart) && Base64Url.DecodeFromChars(randomPart) is { Length: RandomBytes } random
            ? Token(purpose, random, _keys[0])
            : null;

    /// <summary>Form and tag, in memory. A refusal counts in <see cref="Metrics.SecretsRefused"/>; it is told to nobody
    /// apart from an unknown token.</summary>
    /// <returns><c>null</c> if it cannot be a token of this purpose.</returns>
    public TokenCheck? CheckToken(SecretPurpose purpose, string? token)
    {
        if (token is { Length: RandomPartLength } && AcceptsUntagged && purpose is not (SecretPurpose.Webhook or SecretPurpose.HuddleGuest) && Base64Url.IsValid(token)
            && Base64Url.DecodeFromChars(token) is { Length: RandomBytes } untagged)
        {
            string replacement = Token(purpose, untagged, _keys[0]);
            return new TokenCheck(Hash(replacement), Hash(token), replacement, CurrentKeyId);
        }

        if (token is not { Length: TokenLength } || !Base64Url.IsValid(token) || Base64Url.DecodeFromChars(token) is not { Length: RandomBytes + TagBytes } bytes)
        {
            return null;
        }

        ReadOnlySpan<byte> random = bytes.AsSpan(0, RandomBytes);
        ReadOnlySpan<byte> tag = bytes.AsSpan(RandomBytes);
        for (int index = 0; index < _keys.Count; index++)
        {
            if (CryptographicOperations.FixedTimeEquals(tag, _keys[index].Tag(purpose, random).AsSpan(0, TagBytes)))
            {
                if (index == 0)
                {
                    return new TokenCheck(Hash(token), null, null, CurrentKeyId);
                }

                string replacement = Token(purpose, random.ToArray(), _keys[0]);
                return new TokenCheck(Hash(replacement), Hash(token), replacement, CurrentKeyId);
            }
        }

        Refused(purpose);
        return null;
    }

    /// <summary>The hash to store for a token issued here.</summary>
    public static byte[] HashOfIssued(string token) => Hash(token);

    /// <summary>60 random bits and a tag as <c>XXXX-XXXX-XXXX-XXXX</c>.</summary>
    public string NewCode(SecretPurpose purpose)
    {
        string random = RandomNumberGenerator.GetString(CodeCharacters, CodeRandomLength);
        string plain = random + CodeTag(purpose, random, _keys[0]);
        return $"{plain[..4]}-{plain[4..8]}-{plain[8..12]}-{plain[12..]}";
    }

    internal (string Code, byte[] Hash) NewCodeWithHash(SecretPurpose purpose)
    {
        string code = NewCode(purpose);
        return (code, HashCode(purpose, code)!);
    }

    /// <summary>Accepts a code as people type it: any case, with or without hyphens and spaces, and with the letters that
    /// are easily mistaken for digits. Then its tag, with any of the keys.</summary>
    /// <returns><c>null</c> if it cannot be a code of this purpose.</returns>
    public byte[]? HashCode(SecretPurpose purpose, string? typed)
    {
        if (typed is null || typed.Length > 64)
        {
            return null;
        }

        StringBuilder read = new(CodeRandomLength + CodeTagLength);
        foreach (char character in typed.ToUpperInvariant())
        {
            char plain = character switch { 'O' => '0', 'I' or 'L' => '1', _ => character };
            if (CodeCharacters.Contains(plain, StringComparison.Ordinal))
            {
                read.Append(plain);
            }
            else if (plain is not ('-' or ' '))
            {
                return null;
            }
        }

        string code = read.ToString();
        if (code.Length == CodeRandomLength)
        {
            return AcceptsUntagged ? Hash(code) : null;
        }

        if (code.Length != CodeRandomLength + CodeTagLength)
        {
            return null;
        }

        string random = code[..CodeRandomLength];
        byte[] tag = Encoding.ASCII.GetBytes(code[CodeRandomLength..]);
        bool signed = false;
        foreach (SigningKey key in _keys)
        {
            signed |= CryptographicOperations.FixedTimeEquals(tag, Encoding.ASCII.GetBytes(CodeTag(purpose, random, key)));
        }

        if (!signed)
        {
            Refused(purpose);
            return null;
        }

        return Hash(code);
    }

    private static string Token(SecretPurpose purpose, byte[] random, SigningKey key) =>
        Base64Url.EncodeToString([.. random, .. key.Tag(purpose, random)[..TagBytes]]);

    /// <summary>The first 20 bits of the tag, in the characters of codes.</summary>
    private static string CodeTag(SecretPurpose purpose, string random, SigningKey key)
    {
        byte[] tag = key.Tag(purpose, Encoding.ASCII.GetBytes(random));
        int bits = (tag[0] << 12) | (tag[1] << 4) | (tag[2] >> 4);
        return string.Create(CodeTagLength, bits, (characters, value) =>
        {
            for (int index = CodeTagLength - 1; index >= 0; index--)
            {
                characters[index] = CodeCharacters[value & 31];
                value >>= 5;
            }
        });
    }

    private static void Refused(SecretPurpose purpose) => Metrics.SecretsRefused.Add(1, new KeyValuePair<string, object?>("purpose", Label(purpose)));

    internal static string Label(SecretPurpose purpose) => purpose switch
    {
        SecretPurpose.Device => "device",
        SecretPurpose.AdminSession => "admin-session",
        SecretPurpose.Enrolment => "enrolment",
        SecretPurpose.Invitation => "invitation",
        SecretPurpose.Email => "email",
        SecretPurpose.AdminSetup => "admin-setup",
        SecretPurpose.Webhook => "webhook",
        SecretPurpose.HuddleGuest => "huddle-guest",
        _ => throw new ArgumentOutOfRangeException(nameof(purpose)),
    };

    private static byte[] Hash(string secret) => SHA256.HashData(Encoding.UTF8.GetBytes(secret));

    private sealed class SigningKey(byte[] key)
    {
        /// <summary>Eight hexadecimal characters of an HMAC of a fixed text: names the key without telling anything of it.</summary>
        public string Id { get; } = Convert.ToHexStringLower(HMACSHA256.HashData(key, "nexus key id"u8)[..4]);

        /// <summary>HMAC-SHA-256 over the purpose, a zero byte and the random part.</summary>
        public byte[] Tag(SecretPurpose purpose, ReadOnlySpan<byte> random)
        {
            byte[] label = Encoding.ASCII.GetBytes(Label(purpose));
            byte[] message = new byte[label.Length + 1 + random.Length];
            label.CopyTo(message, 0);
            random.CopyTo(message.AsSpan(label.Length + 1));
            return HMACSHA256.HashData(key, message);
        }
    }
}
