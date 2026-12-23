using CapFrameX.Service.Core.Security;

namespace CapFrameX.Service.Shared.Tests.Security;

/// <summary>A token never gets into what is written down.</summary>
public sealed class TokenRedactionTests
{
    private static readonly SessionToken Token = SessionToken.Generate();

    [Fact]
    public void This_sessions_token_is_left_out_wherever_it_stands()
    {
        var text = TokenRedaction.Redact($"header {Token.Value}, again \"{Token.Value}\"", Token);

        Assert.Equal("header (left out), again \"(left out)\"", text);
    }

    [Theory]
    [InlineData("GET http://127.0.0.1:17337/api/events?access_token=OldOldOld - - -", "GET http://127.0.0.1:17337/api/events?access_token=(left out) - - -")]
    [InlineData("/api/stream?a=1&Access_Token=x-y_z&b=2", "/api/stream?a=1&Access_Token=(left out)&b=2")]
    [InlineData("'/api/events?access_token=abc'", "'/api/events?access_token=(left out)'")]
    public void Every_other_token_in_an_address_is_left_out(string line, string written)
    {
        // That of the service before, or a wrong one, which may be right elsewhere.
        Assert.Equal(written, TokenRedaction.Redact(line, Token));
    }

    [Fact]
    public void Anything_else_stays_as_it_is()
    {
        const string line = "Refused GET /api/events: InvalidToken.";

        Assert.Equal(line, TokenRedaction.Redact(line, Token));
    }
}
