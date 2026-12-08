using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using WorkflowEngine.Core;

namespace WorkflowEngine.Infrastructure;

/// <summary>What the API shows about a connection. The credential never leaves the server (CA-100f).</summary>
public sealed record Connection(Guid Id, string Provider, string Name, string BaseUrl, bool Revoked);

public sealed record NewConnection(string? Provider, string? Name, string? BaseUrl, string? HeaderName, string? Credential);

/// <summary>A usable connection with its decrypted credential, only for the code that contacts the provider.</summary>
internal sealed record OpenConnection(string OwnerId, string Provider, Uri BaseUrl, string? HeaderName, string? Credential);

/// <summary>Personal connections and operations (RF-100, RF-101).</summary>
public sealed class ServiceRegistry(WorkflowDatabase db, IDataProtectionProvider protection, IConfiguration configuration)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IDataProtector protector = protection.CreateProtector("Connections");

    public async Task<IReadOnlyList<Connection>> ListAsync(string ownerId, CancellationToken cancellation) =>
        await db.Set<StoredConnection>().Where(c => c.OwnerId == ownerId).OrderBy(c => c.Name)
            .Select(c => new Connection(c.Id, c.Provider, c.Name, c.BaseUrl, c.Revoked)).ToListAsync(cancellation);

    public async Task<(Connection? Created, string? Error)> ConnectAsync(string ownerId, NewConnection request, CancellationToken cancellation)
    {
        var (provider, name, address, header, credential) = request;
        header = header?.Trim() ?? "";
        credential = credential?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(name) || name.Length > 80) return (null, "Write a name of at most 80 characters.");
        if (provider == "openai")
            (address, header) = (configuration["Providers:OpenAI:BaseUrl"] ?? "https://api.openai.com", "Authorization");
        else if (provider == "shopify") header = "";
        else if (!ServiceOperations.ValidProvider(provider)) return (null, "Use a service ID with lowercase letters, numbers and -.");

        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https")
            || url.UserInfo != "" || url.PathAndQuery != "/" || url.Fragment != "")
            return (null, "Write an address such as https://api.example.com, without a path.");
        if (url.Scheme == "http" && configuration.GetValue<bool>("Webhooks:BlockPrivateNetworks") && url != EngineSetup.SimulatorUrl(configuration))
            return (null, "Use an https address.");
        if (credential == "" && (header != "" || provider == "shopify")) return (null, "Write the key of the service.");
        if (credential != "" && header == "" && provider != "shopify") return (null, "Write the header that carries the key.");
        if (credential.Length > 4000 || credential.Any(c => c is < ' ' or > '~')) return (null, "The key has characters that are not valid.");
        if (!header.All(c => char.IsAsciiLetterOrDigit(c) || c == '-')) return (null, "The header name is not valid.");
        if (provider == "openai") credential = "Bearer " + credential;

        var row = new StoredConnection
        {
            Id = Guid.NewGuid(), OwnerId = ownerId, Provider = provider!, Name = name.Trim(), BaseUrl = url.ToString(),
            HeaderName = header == "" ? null : header, ProtectedCredential = credential == "" ? null : protector.Protect(credential)
        };
        db.Add(row);
        await db.SaveChangesAsync(cancellation);
        return (new(row.Id, row.Provider, row.Name, row.BaseUrl, false), null);
    }

    public async Task<bool> RevokeAsync(string ownerId, Guid id, CancellationToken cancellation) =>
        await db.Set<StoredConnection>().Where(c => c.Id == id && c.OwnerId == ownerId).ExecuteUpdateAsync(row => row
            .SetProperty(c => c.Revoked, true).SetProperty(c => c.ProtectedCredential, (string?)null), cancellation) == 1;

    internal async Task<OpenConnection?> OpenAsync(string? id, CancellationToken cancellation)
    {
        if (!Guid.TryParse(id, out var key)) return null;
        var row = await db.Set<StoredConnection>().AsNoTracking().SingleOrDefaultAsync(c => c.Id == key && !c.Revoked, cancellation);
        return row == null ? null : new(row.OwnerId, row.Provider, new(row.BaseUrl), row.HeaderName,
            row.ProtectedCredential == null ? null : protector.Unprotect(row.ProtectedCredential));
    }

    /// <summary>Checks that every connection of a diagram belongs to its owner and, to activate, that it can be used.</summary>
    public async Task<IReadOnlyList<string>> CheckAsync(string ownerId, WorkflowDiagram diagram, bool activating, CancellationToken cancellation)
    {
        var connected = diagram.Nodes.Where(node => node.ConnectionId != null).ToArray();
        if (connected.Length == 0) return [];
        var own = (await ListAsync(ownerId, cancellation)).ToDictionary(c => c.Id.ToString());
        var catalog = await CatalogAsync(ownerId, cancellation);
        var errors = new List<string>();
        foreach (var node in connected)
        {
            if (!own.TryGetValue(node.ConnectionId!, out var connection)) errors.Add($"{node.Id}: unknown connection");
            else if (!activating) continue;
            else if (connection.Revoked) errors.Add($"{node.Id}: the connection was revoked");
            else if (node.Type == "Event")
            {
                if (connection.Provider != "shopify") errors.Add($"{node.Id}: choose a Shopify connection");
                else if (!node.Parameters.TryGetProperty("eventType", out var type) || type.ValueKind != JsonValueKind.String
                    || !type.ValueEquals(ServiceOperations.ShopifyOrder))
                    errors.Add($"{node.Id}: use the event type {ServiceOperations.ShopifyOrder}");
            }
            else if (node.Type != "Action") errors.Add($"{node.Id}: this node does not use a connection");
            else if (catalog.Find(node.Operation ?? "") is { Provider: { } provider } && provider != connection.Provider)
                errors.Add($"{node.Id}: choose a connection to {provider}");
        }
        return errors;
    }

    /// <summary>Built-in operations and the latest version of each operation of the owner.</summary>
    public async Task<OperationCatalog> CatalogAsync(string ownerId, CancellationToken cancellation) =>
        OperationCatalog.BuiltIn.With((await OperationsAsync(ownerId, cancellation)).Select(operation => operation.ToOperation()));

    private async Task<IReadOnlyList<HttpOperation>> OperationsAsync(string ownerId, CancellationToken cancellation) =>
        (await db.Set<StoredOperation>().AsNoTracking().Where(o => o.OwnerId == ownerId).ToListAsync(cancellation))
        .GroupBy(o => o.Name).Select(versions => Read(versions.MaxBy(o => o.Number)!)).ToArray();

    internal async Task<HttpOperation?> FindOperationAsync(string ownerId, CompiledNode node, CancellationToken cancellation)
    {
        var operation = ServiceOperations.OpenAiSummarize;
        if (node.Operation != operation.Name)
        {
            if (!int.TryParse(node.OperationVersion, out var number)) return null;
            var row = await db.Set<StoredOperation>().AsNoTracking()
                .SingleOrDefaultAsync(o => o.OwnerId == ownerId && o.Name == node.Operation && o.Number == number, cancellation);
            if (row == null) return null;
            operation = Read(row);
        }
        return operation.Digest() == node.AdapterDigest ? operation : null;
    }

    /// <summary>Saves a new version. Active workflows keep the version they were activated with.</summary>
    public async Task<HttpOperation> PublishAsync(string ownerId, HttpOperation operation, CancellationToken cancellation)
    {
        var last = await db.Set<StoredOperation>().Where(o => o.OwnerId == ownerId && o.Name == operation.Name)
            .MaxAsync(o => (int?)o.Number, cancellation) ?? 0;
        operation = operation with { Version = (last + 1).ToString() };
        db.Add(new StoredOperation
        {
            OwnerId = ownerId, Name = operation.Name, Number = last + 1, Descriptor = JsonSerializer.Serialize(operation, Json)
        });
        await db.SaveChangesAsync(cancellation);
        return operation;
    }

    private static HttpOperation Read(StoredOperation row) => JsonSerializer.Deserialize<HttpOperation>(row.Descriptor, Json)!;
}
