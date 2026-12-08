using System.Text.Json.Nodes;

namespace WorkflowEngine.Simulator;

public sealed record Message(long Id, string Service, string Destination, JsonNode? Content, string? Reference, DateTimeOffset ReceivedAt);

/// <summary>Kind is error, latency, network or late. Remaining is null while the failure stays until it is turned off.</summary>
public sealed record Failure(string Kind, int Status = 500, double Seconds = 12, int? Remaining = null);

public sealed record Answer(string Path, int Status, JsonNode? Body);

/// <summary>Everything the simulator remembers, in memory.</summary>
public sealed class Inbox(TimeProvider clock)
{
    private const int Capacity = 1000;
    private readonly Lock gate = new();
    private readonly LinkedList<Message> messages = [];
    private readonly HashSet<(string, string)> references = [];
    private readonly Dictionary<string, Failure> failures = [];
    private readonly Dictionary<string, Answer> answers = [];
    private long lastId;

    /// <summary>Records a message once per reference (CA-90c).</summary>
    public void Receive(string service, string destination, JsonNode? content, string? reference)
    {
        lock (gate)
        {
            if (reference != null && !references.Add((service, reference))) return;
            messages.AddFirst(new Message(++lastId, service, destination, content, reference, clock.GetUtcNow()));
            if (messages.Count <= Capacity) return;
            var oldest = messages.Last!.Value;
            if (oldest.Reference != null) references.Remove((oldest.Service, oldest.Reference));
            messages.RemoveLast();
        }
    }

    public Message[] List(string? service)
    {
        lock (gate) return messages.Where(m => string.IsNullOrEmpty(service) || m.Service == service).ToArray();
    }

    public void Clear()
    {
        lock (gate)
        {
            messages.Clear();
            references.Clear();
        }
    }

    /// <summary>Returns the failure for this request and turns it off after its last use (CA-91b).</summary>
    public Failure? TakeFailure(string service)
    {
        lock (gate)
        {
            if (!failures.TryGetValue(service, out var failure)) return null;
            if (failure.Remaining is { } remaining)
            {
                if (remaining <= 1) failures.Remove(service);
                else failures[service] = failure with { Remaining = remaining - 1 };
            }
            return failure;
        }
    }

    public Dictionary<string, Failure> Failures()
    {
        lock (gate) return new(failures);
    }

    public void SetFailure(string service, Failure? failure)
    {
        lock (gate)
        {
            if (failure == null) failures.Remove(service);
            else failures[service] = failure;
        }
    }

    public Answer[] Answers()
    {
        lock (gate) return answers.Values.OrderBy(a => a.Path).ToArray();
    }

    public void SetAnswer(Answer answer)
    {
        lock (gate) answers[answer.Path] = answer;
    }

    public Answer FindAnswer(string path)
    {
        lock (gate) return answers.GetValueOrDefault(path) ?? new(path, 200, new JsonObject());
    }
}
