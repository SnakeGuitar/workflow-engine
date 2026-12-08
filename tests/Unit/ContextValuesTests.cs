using System.Text.Json.Nodes;
using WorkflowEngine.Core;
using Xunit;

namespace WorkflowEngine.Tests.Unit;

public class ContextValuesTests
{
    private static readonly JsonNode Context = JsonNode.Parse(
        """{"event":{"userId":"a\"b/c","age":20,"tags":["new","vip"],"nothing":null},"nodes":{"check-1":{"response":{"active":false}}}}""")!;

    [Theory]
    [InlineData("event.age", "=", "20", true)]
    [InlineData("event.age", "=", "\"20\"", true)]
    [InlineData("event.age", "≠", "20", false)]
    [InlineData("event.age", ">", "9", true)]
    [InlineData("event.age", "≥", "20", true)]
    [InlineData("event.age", "<", "20", false)]
    [InlineData("event.age", "≤", "20", true)]
    [InlineData("event.userId", "contains", "\"b/\"", true)]
    [InlineData("event.userId", ">", "5", false)]
    [InlineData("event.tags", "contains", "\"vip\"", true)]
    [InlineData("event.tags.0", "=", "\"new\"", true)]
    [InlineData("event.tags", "exists", "null", true)]
    [InlineData("nodes.check-1.response.active", "=", "false", true)]
    [InlineData("nodes.check-1.response.active", "=", "true", false)]
    public void ConditionsCompareContextValues(string path, string comparison, string literal, bool expected) =>
        Assert.Equal(expected, ContextValues.Matches(ContextValues.Find(Context, path)!, comparison, JsonNode.Parse(literal)));

    [Theory]
    [InlineData("event.unknown")]
    [InlineData("event.nothing")]
    [InlineData("event.age.more")]
    [InlineData("event.tags.7")]
    public void MissingDataIsNotFound(string path) => Assert.Null(ContextValues.Find(Context, path));

    [Fact]
    public void VariablesKeepJsonAndUrlsValid()
    {
        var parameters = new JsonObject
        {
            ["url"] = "http://host/users/{event.userId}", ["body"] = """{"userId": "{event.userId}"}""",
            ["text"] = "{event.userId} is {event.age} {not a variable}"
        };
        var result = ContextValues.Resolve(parameters, Context);
        Assert.Equal("http://host/users/a%22b%2Fc", (string?)result["url"]);
        Assert.Equal("a\"b/c", (string?)JsonNode.Parse((string)result["body"]!)!["userId"]);
        Assert.Equal("a\"b/c is 20 {not a variable}", (string?)result["text"]);
    }

    [Fact]
    public void MissingVariableIsNamed()
    {
        var error = Assert.Throws<MissingVariableException>(() => ContextValues.Resolve(new() { ["text"] = "{event.phone}" }, Context));
        Assert.Contains("event.phone", error.Message);
    }
}
