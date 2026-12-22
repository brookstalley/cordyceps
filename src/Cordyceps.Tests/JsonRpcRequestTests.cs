using System.Text.Json;
using Cordyceps.Core;
using Xunit;

namespace Cordyceps.Tests;

/// <summary>
/// Tests for <see cref="JsonRpcRequest"/>, which decides whether the transport blames the client.
/// Whatever it accepts can no longer be answered with HTTP 400, and whatever it refuses always is.
/// </summary>
public class JsonRpcRequestTests
{
    private static JsonRpcRequest Accepted(string json)
    {
        Assert.True(JsonRpcRequest.TryParse(json, out var request, out var error), error);
        Assert.Null(error);
        return request;
    }

    [Fact]
    public void ARequestIsReadWhole()
    {
        using var request = Accepted(
            "{\"jsonrpc\":\"2.0\",\"id\":7,\"method\":\"tools/call\",\"params\":{\"name\":\"gh_canvas\"}}");

        Assert.Equal("tools/call", request.Method);
        Assert.Equal("gh_canvas", request.Params.GetProperty("name").GetString());
        Assert.Equal(7, request.Id.Value.GetInt32());
        Assert.False(request.IsNotification);
    }

    [Fact]
    public void AnAbsentIdIsANotification()
    {
        using var request = Accepted("{\"method\":\"notifications/initialized\"}");

        Assert.True(request.IsNotification);
        Assert.Null(request.Id);
        Assert.Equal(JsonValueKind.Undefined, request.Params.ValueKind);
    }

    [Fact]
    public void ANullIdIsStillARequest()
    {
        using var request = Accepted("{\"method\":\"ping\",\"id\":null}");

        Assert.False(request.IsNotification);
        Assert.Equal(JsonValueKind.Null, request.Id.Value.ValueKind);
    }

    [Theory]
    [InlineData("{\"id\":1}")]
    [InlineData("{\"id\":1,\"method\":null}")]
    public void AMissingMethodIsLeftToDispatch(string json)
    {
        // Dispatch answers "Unknown method" with the id; a 400 would lose the id.
        using var request = Accepted(json);

        Assert.Null(request.Method);
        Assert.Equal(1, request.Id.Value.GetInt32());
    }

    [Fact]
    public void ParamsOfAnyShapeAreLeftToTheMethod()
    {
        using var request = Accepted("{\"id\":1,\"method\":\"tools/call\",\"params\":[1,2]}");

        Assert.Equal(JsonValueKind.Array, request.Params.ValueKind);
    }

    [Fact]
    public void TheIdOutlivesTheRequest()
    {
        var request = Accepted("{\"id\":\"abc\",\"method\":\"ping\"}");
        var id = request.Id;
        request.Dispose();

        Assert.Equal("abc", id.Value.GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{\"method\":\"ping\"")]
    [InlineData("not json")]
    public void TextThatIsNotJsonIsMalformed(string json) => AssertMalformed(json, "not valid JSON");

    [Theory]
    [InlineData("[{\"id\":1,\"method\":\"ping\"}]", "an array")]
    [InlineData("\"ping\"", "a string")]
    [InlineData("5", "a number")]
    [InlineData("true", "a boolean")]
    [InlineData("null", "null")]
    public void JsonThatIsNotOneObjectIsMalformed(string json, string named) => AssertMalformed(json, named);

    [Theory]
    [InlineData("{\"id\":1,\"method\":5}", "a number")]
    [InlineData("{\"id\":1,\"method\":{}}", "an object")]
    public void AMethodThatIsNotTextIsMalformed(string json, string named) => AssertMalformed(json, named);

    [Fact]
    public void AMethodWithHalfACharacterIsMalformed() =>
        // Valid JSON to the parser; only reading the text fails, and not with a JsonException.
        AssertMalformed("{\"id\":1,\"method\":\"\\ud800\"}", "cannot be read");

    [Theory]
    [InlineData("\"\\ud800\"")]
    [InlineData("[\"\\ud800\"]")]
    public void AnIdThatCannotBeEchoedIsMalformed(string id) =>
        // Refused before dispatch: found out later, the tool would have run and its reply be lost.
        AssertMalformed("{\"id\":" + id + ",\"method\":\"ping\"}", "cannot be read");

    private static void AssertMalformed(string json, string because)
    {
        Assert.False(JsonRpcRequest.TryParse(json, out var request, out var error));
        Assert.Null(request);
        Assert.Contains(because, error);
    }
}
