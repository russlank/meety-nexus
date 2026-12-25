using System.Buffers.Text;
using System.Security.Cryptography;
using Meety.Nexus.Server.Accounts;
using Microsoft.Extensions.Options;

namespace Meety.Nexus.UnitTests;

public sealed class SecretsTests
{
    private static readonly string OldKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    private static readonly string NewKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    private static Secrets With(params string[] keys) => new(Options.Create(new SecretOptions { SigningKeys = keys }));

    [Fact]
    public void Code_HasSixteenReadableCharacters_AndIsReadAsPeopleTypeIt()
    {
        Secrets secrets = With(NewKey);
        string code = secrets.NewCode(SecretPurpose.Enrolment);
        Assert.Matches("^[0-9A-HJKMNP-TV-Z]{4}(-[0-9A-HJKMNP-TV-Z]{4}){3}$", code);
        Assert.NotEqual(code, secrets.NewCode(SecretPurpose.Enrolment));

        byte[]? expected = secrets.HashCode(SecretPurpose.Enrolment, code);
        Assert.NotNull(expected);
        string typed = $" {code.Replace("-", " ", StringComparison.Ordinal).ToLowerInvariant().Replace('0', 'o').Replace('1', 'l')} ";
        Assert.Equal(expected, secrets.HashCode(SecretPurpose.Enrolment, typed));
        Assert.Equal(expected, secrets.HashCode(SecretPurpose.Enrolment, code.Replace("-", string.Empty, StringComparison.Ordinal)));
    }

    [Fact]
    public void Code_WithAWrongTag_OrOfAnotherPurpose_IsRefusedInMemory()
    {
        Secrets secrets = With(NewKey);
        string code = secrets.NewCode(SecretPurpose.Invitation);
        Assert.Null(secrets.HashCode(SecretPurpose.Enrolment, code));
        char last = code[^1] == 'Z' ? 'Y' : 'Z';
        Assert.Null(secrets.HashCode(SecretPurpose.Invitation, code[..^1] + last));
        Assert.Null(With(OldKey).HashCode(SecretPurpose.Invitation, code));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0123-ABCD-101")]
    [InlineData("0123-ABCD-1010-ABC")]
    [InlineData("0123-ABCD-101U")]
    [InlineData("0123_ABCD_1010")]
    public void Code_InAnotherForm_IsNone(string? typed) => Assert.Null(With(NewKey).HashCode(SecretPurpose.Enrolment, typed));

    [Fact]
    public void UntaggedCode_FromBeforeSigning_IsStillRead() =>
        Assert.Equal(With(NewKey).HashCode(SecretPurpose.Enrolment, "0123-ABCD-1010"), With(NewKey).HashCode(SecretPurpose.Enrolment, " o123 abcd iOlo "));

    [Fact]
    public void Token_IsAcceptedForItsPurpose_AndRefusedOtherwise()
    {
        Secrets secrets = With(NewKey);
        string token = secrets.NewToken(SecretPurpose.Device);
        Assert.Equal(Secrets.TokenLength, token.Length);
        TokenCheck? check = secrets.CheckToken(SecretPurpose.Device, token);
        Assert.NotNull(check);
        Assert.Equal(Secrets.HashOfIssued(token), check.Hash);
        Assert.Null(check.Replacement);
        Assert.Null(secrets.CheckToken(SecretPurpose.AdminSession, token));
        Assert.Null(secrets.CheckToken(SecretPurpose.Device, token + "A"));
        Assert.Null(secrets.CheckToken(SecretPurpose.Device, new string('!', Secrets.TokenLength)));
        Assert.Null(secrets.CheckToken(SecretPurpose.Device, Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(48))));
        Assert.Null(secrets.CheckToken(SecretPurpose.Device, null));
    }

    [Fact]
    public void ChosenRandomPart_AlwaysGivesTheSameToken()
    {
        Secrets secrets = With(NewKey);
        string part = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        string? token = secrets.CompleteToken(SecretPurpose.Device, part);
        Assert.NotNull(token);
        Assert.Equal(token, secrets.CompleteToken(SecretPurpose.Device, part));
        Assert.NotNull(secrets.CheckToken(SecretPurpose.Device, token));
        Assert.Null(secrets.CompleteToken(SecretPurpose.Device, "short"));
        Assert.Null(secrets.CompleteToken(SecretPurpose.Device, token));
    }

    [Fact]
    public void Token_OfAnOlderKey_OrUntagged_IsReplaced_TheSameWayEveryTime()
    {
        string old = With(OldKey).NewToken(SecretPurpose.Device);
        Secrets rotated = With(NewKey, OldKey);
        TokenCheck check = rotated.CheckToken(SecretPurpose.Device, old)!;
        Assert.Equal(Secrets.HashOfIssued(old), check.Former);
        Assert.NotNull(check.Replacement);
        Assert.Equal(check.Replacement, rotated.CheckToken(SecretPurpose.Device, old)!.Replacement);
        Assert.Null(rotated.CheckToken(SecretPurpose.Device, check.Replacement)!.Replacement);
        Assert.Equal(rotated.CurrentKeyId, check.KeyId);
        Assert.Null(With(NewKey).CheckToken(SecretPurpose.Device, old)); // The old key is gone: signed out.

        string untagged = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        TokenCheck before = rotated.CheckToken(SecretPurpose.Device, untagged)!;
        Assert.Equal(Secrets.HashOfIssued(untagged), before.Former);
        Assert.Equal(rotated.CompleteToken(SecretPurpose.Device, untagged), before.Replacement);
    }

    [Fact]
    public void WebhookToken_IsNeverUntagged_AndOfAnOlderKeyIsKnownByItsOwnHash()
    {
        Assert.Null(With(NewKey).CheckToken(SecretPurpose.Webhook, Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32))));

        string old = With(OldKey).NewToken(SecretPurpose.Webhook);
        TokenCheck check = Assert.IsType<TokenCheck>(With(NewKey, OldKey).CheckToken(SecretPurpose.Webhook, old));
        Assert.Equal(Secrets.HashOfIssued(old), check.Former); // Webhooks look it up by this one: nobody can replace it.
        Assert.Null(With(NewKey).CheckToken(SecretPurpose.Webhook, old));
    }

    [Fact]
    public void Keys_AreRequired_AndNeverNamed()
    {
        SecretOptionsValidator validator = new();
        Assert.True(validator.Validate(null, new SecretOptions { SigningKeys = [NewKey, OldKey] }).Succeeded);
        Assert.True(validator.Validate(null, new SecretOptions()).Failed);
        Assert.True(validator.Validate(null, new SecretOptions { SigningKeys = ["", " "] }).Failed);
        Assert.True(validator.Validate(null, new SecretOptions { SigningKeys = [NewKey, ""] }).Succeeded);
        string shortKey = Convert.ToBase64String(new byte[16]);
        ValidateOptionsResult refused = validator.Validate(null, new SecretOptions { SigningKeys = [NewKey, shortKey, "not base64!"] });
        Assert.True(refused.Failed);
        Assert.DoesNotContain(shortKey, refused.FailureMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(NewKey, refused.FailureMessage, StringComparison.Ordinal);
        Assert.True(validator.Validate(null, new SecretOptions { SigningKeys = [NewKey, NewKey] }).Failed);
        Assert.NotEqual(With(NewKey).CurrentKeyId, With(OldKey).CurrentKeyId);
    }
}
