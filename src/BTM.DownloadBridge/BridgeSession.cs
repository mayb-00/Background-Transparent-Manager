using System.Buffers.Binary;
using System.Text.Json;
using BTM.Core;

namespace BTM.DownloadBridge;

// One pipe, one finite study. A fresh challenge binds a reply to a request; it does not authenticate a browser.
internal sealed class BridgeSession
{
    internal const int Limit = 512;
    private readonly DownloadStudy study = new();
    private readonly HashSet<string> keys = new(StringComparer.Ordinal) { "v", "reply", "open", "states" };
    private string? ticket = Guid.NewGuid().ToString("N");
    private int frames;
    private TimeSpan previous;
    internal string? Ticket => ticket;
    internal sealed record Summary(DownloadFinding Finding, int Total, int Pending, int Completed, int Attention);

    internal Summary Accept(ReadOnlyMemory<byte> body, TimeSpan now)
    {
        string expected = ticket ?? throw new InvalidDataException();
        ticket = null; // Any parse or validation failure permanently closes this pipe.
        if (body.Length is < 1 or > Limit || now < previous || now - previous > TimeSpan.FromSeconds(3) ||
            now >= TimeSpan.FromMinutes(30)) throw new InvalidDataException();
        using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { MaxDepth = 2 });
        var obj = doc.RootElement;
        if (obj.ValueKind != JsonValueKind.Object) throw new InvalidDataException();
        var left = new HashSet<string>(keys, StringComparer.Ordinal);
        foreach (var field in obj.EnumerateObject())
            if (!left.Remove(field.Name)) throw new InvalidDataException();
        if (left.Count != 0 || obj.GetProperty("v").GetInt32() != 1 || obj.GetProperty("reply").GetString() != expected ||
            obj.GetProperty("states").GetString() is not { Length: <= 128 } states) throw new InvalidDataException();
        bool open = obj.GetProperty("open").GetBoolean();
        var slots = states.Select(c => c switch
        {
            'A' => TransferState.Active, 'P' => TransferState.Paused, 'R' => TransferState.Resumable,
            'I' => TransferState.Interrupted, 'X' => TransferState.Canceled, 'D' => TransferState.Complete,
            _ => throw new InvalidDataException()
        }).ToArray();
        var finding = study.Observe(new(now, open ? 1 : 0, true, slots));
        if (finding == DownloadFinding.Unverified) throw new InvalidDataException();
        int pending = states.Count(c => c is 'A' or 'P');
        int done = states.Count(c => c == 'D');
        previous = now;
        if (++frames < 1800) ticket = Guid.NewGuid().ToString("N");
        return new(finding, slots.Length, pending, done, slots.Length - pending - done);
    }

    internal static byte[] Receive(Stream input)
    {
        Span<byte> prefix = stackalloc byte[4];
        input.ReadExactly(prefix);
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length is < 1 or > Limit) throw new InvalidDataException();
        var data = new byte[length];
        input.ReadExactly(data);
        return data;
    }
    internal static void Send(Stream output, object response)
    {
        var data = JsonSerializer.SerializeToUtf8Bytes(response);
        if (data.Length > Limit) throw new InvalidDataException();
        Span<byte> prefix = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(prefix, data.Length);
        output.Write(prefix);
        output.Write(data);
        output.Flush();
    }
}
