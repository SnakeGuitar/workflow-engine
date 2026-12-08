using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.VisualBasic.FileIO;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

/// <summary>Immutable files produced by executions (RF-102).</summary>
public sealed class ArtifactStore(IServiceScopeFactory scopes, TimeProvider clock)
{
    /// <summary>Publishes a file once per execution, node and name, also when the step runs again after a crash.</summary>
    public async Task<JsonObject> PublishAsync(ActionCall call, string fileName, string mediaType, byte[] content, CancellationToken cancellation)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkflowDatabase>();
        var digest = Convert.ToHexStringLower(SHA256.HashData(content));
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "Artifacts" ("Id", "ExecutionId", "Node", "FileName", "MediaType", "Size", "Sha256", "Content", "CreatedAt")
            VALUES ({Guid.NewGuid()}, {call.ExecutionId}, {call.Node.Id}, {fileName}, {mediaType}, {content.LongLength}, {digest},
                {content}, {clock.GetUtcNow()})
            ON CONFLICT DO NOTHING
            """, cancellation);
        var saved = await db.Set<StoredArtifact>()
            .Where(a => a.ExecutionId == call.ExecutionId && a.Node == call.Node.Id && a.FileName == fileName)
            .Select(a => new { a.Id, a.Size, a.Sha256 }).SingleAsync(cancellation);
        return new() { ["artifactId"] = saved.Id.ToString(), ["fileName"] = fileName, ["size"] = saved.Size, ["sha256"] = saved.Sha256 };
    }

    /// <summary>Only the workflow owner can read a file.</summary>
    public async Task<(string FileName, string MediaType, byte[] Content)?> ReadAsync(Guid id, string userId, CancellationToken cancellation)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<WorkflowDatabase>();
        var file = await (from artifact in db.Set<StoredArtifact>()
                          join execution in db.Set<StoredExecution>() on artifact.ExecutionId equals execution.Id
                          join workflow in db.Set<StoredWorkflow>() on execution.WorkflowId equals workflow.Id
                          where artifact.Id == id && workflow.OwnerId == userId
                          select new { artifact.FileName, artifact.MediaType, artifact.Content }).SingleOrDefaultAsync(cancellation);
        return file == null ? null : (file.FileName, file.MediaType, file.Content);
    }
}

public sealed class DocumentAction(ArtifactStore artifacts) : IAction
{
    public string Name => "local.document";
    public bool StoresResponse => true;
    public string Summarize(JsonObject parameters) => $"{parameters.Text("format")}: {parameters.Text("title")}";

    public async Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation)
    {
        var format = parameters.Text("format");
        if (OfficeFiles.Create(format, parameters.Text("title"), parameters.Text("content")) is not { } file)
            return new(ActionOutcome.PermanentFailure, Error: "Use docx, pptx or xlsx.");
        return new(ActionOutcome.Success, Response:
            await artifacts.PublishAsync(call, $"{call.Node.Id}.{format}", file.MediaType, file.Content, cancellation));
    }
}

/// <summary>Counts and averages a CSV by group, and finds its longest increasing run (CA-102b).</summary>
public sealed class AnalyzeAction(ArtifactStore artifacts) : IAction
{
    public string Name => "local.analyze";
    public bool StoresResponse => true;
    public string Summarize(JsonObject parameters) => $"{parameters.Text("value")} by {parameters.Text("groupBy")}";

    public async Task<ActionResult> ExecuteAsync(JsonObject parameters, ActionCall call, CancellationToken cancellation)
    {
        string report;
        try { report = Analyze(parameters.Text("data"), parameters.Text("groupBy"), parameters.Text("value")); }
        catch (FormatException error) { return new(ActionOutcome.PermanentFailure, Error: error.Message); }
        catch (Exception error) when (error is MalformedLineException or OverflowException)
        {
            return new(ActionOutcome.PermanentFailure, Error: "The data is not a valid CSV.");
        }
        var response = await artifacts.PublishAsync(call, $"{call.Node.Id}.txt", "text/plain; charset=utf-8",
            Encoding.UTF8.GetBytes(report), cancellation);
        response["report"] = report;
        return new(ActionOutcome.Success, Response: response);
    }

    public static string Analyze(string csv, string groupBy, string valueName)
    {
        using var parser = new TextFieldParser(new StringReader(csv)) { Delimiters = [","], HasFieldsEnclosedInQuotes = true };
        var header = parser.ReadFields() ?? throw new FormatException("The data is empty.");
        int group = Array.IndexOf(header, groupBy), value = Array.IndexOf(header, valueName);
        if (group < 0 || value < 0) throw new FormatException($"The data has no column {(group < 0 ? groupBy : valueName)}.");
        var rows = new List<(string Group, decimal Value)>();
        while (parser.ReadFields() is { } fields)
        {
            if (fields.Length != header.Length
                || !decimal.TryParse(fields[value], NumberStyles.Float, CultureInfo.InvariantCulture, out var number))
                throw new FormatException($"Data row {rows.Count + 1} is not valid.");
            rows.Add((fields[group], number));
        }
        if (rows.Count == 0) throw new FormatException("The data has no rows.");

        int bestStart = 0, bestLength = 1, start = 0;
        for (var i = 1; i < rows.Count; i++)
        {
            if (rows[i].Value <= rows[i - 1].Value) start = i;
            if (i - start + 1 > bestLength) (bestStart, bestLength) = (start, i - start + 1);
        }
        var lines = rows.GroupBy(row => row.Group).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g =>
            string.Create(CultureInfo.InvariantCulture, $"{g.Key}: count {g.Count()}, mean {g.Average(row => row.Value):0.######}"));
        var run = rows.Skip(bestStart).Take(bestLength).Select(row => row.Value.ToString("0.######", CultureInfo.InvariantCulture));
        return string.Join('\n', lines.Append($"Longest increasing run: {string.Join(", ", run)} (length {bestLength})"));
    }
}
