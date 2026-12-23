using System.Diagnostics;
using BTM.DownloadBridge;

// Test transport only. No browser origin arguments, installer, registry, listener, logs or executable commands.
if (args is not ["--lab"] || !Console.IsInputRedirected || !Console.IsOutputRedirected) return 2;
var clock = Stopwatch.StartNew();
var input = Console.OpenStandardInput();
var output = Console.OpenStandardOutput();
var session = new BridgeSession();
try
{
    BridgeSession.Summary? result = null;
    while (true)
    {
        var step = Task.Run(() =>
        {
            BridgeSession.Send(output, new { v = 1, challenge = session.Ticket, finding = result?.Finding.ToString(),
                total = result?.Total, pending = result?.Pending, completed = result?.Completed, attention = result?.Attention });
            return session.Ticket == null ? null : BridgeSession.Receive(input);
        });
        var data = await step.WaitAsync(TimeSpan.FromSeconds(3));
        if (data == null) return 0;
        result = session.Accept(data, clock.Elapsed);
    }
}
catch (Exception ex) when (ex is not OutOfMemoryException)
{
    // EOF, malformed input and timeout never imply that downloads finished.
    return 1;
}
