using Meety.Nexus.Server.Messaging;

namespace Meety.Nexus.UnitTests;

public sealed class MentionTests
{
    [Theory]
    [InlineData("@bob hi", "bob")]
    [InlineData("Hi @Bob.", "bob")]
    [InlineData("(@anna.lind), @ben-k!", "anna.lind ben-k")]
    [InlineData("@channel and @here", "channel here")]
    [InlineData("Thanks,@bob", "bob")]
    public void Names_AtWordStarts_AnyCase(string text, string expected) =>
        Assert.Subset(Mentions.Candidates(text).ToHashSet(), expected.Split(' ').ToHashSet());

    [Fact]
    public void TrailingPunctuation_MayBelongToTheSentence() =>
        Assert.Equal("bob bob.", string.Join(' ', Mentions.Candidates("Ask @bob.").Order(StringComparer.Ordinal)));

    [Theory]
    [InlineData("bob@example.com")]
    [InlineData("see /path/@bob")]
    [InlineData("`@bob`")]
    [InlineData("```\n@bob\n```")]
    [InlineData("@b")]
    [InlineData("@@bob")]
    [InlineData(null)]
    public void NoMentions_InAddressesPathsOrCode(string? text) => Assert.Empty(Mentions.Candidates(text));

    [Fact]
    public void CodeBlocks_EndAtTheirFence() =>
        Assert.Equal("carol", Assert.Single(Mentions.Candidates("```\n@bob\n```\nthen @carol")));
}
