using System.Diagnostics;

namespace BTM.DownloadBridge;

internal static class BridgeTransport
{
    internal static async Task<int> Run(TimeSpan budget)
    {
        if (!Console.IsInputRedirected || !Console.IsOutputRedirected || budget <= TimeSpan.Zero || budget > TimeSpan.FromMinutes(30)) return 2;
        var clock = Stopwatch.StartNew();
        var input = Console.OpenStandardInput();
        var output = Console.OpenStandardOutput();
        var session = new BridgeSession();
        try
        {
            BridgeSession.Summary? result = null;
            while (true)
            {
                var remaining = budget - clock.Elapsed;
                if (remaining <= TimeSpan.Zero) return 1;
                var step = Task.Run(() =>
                {
                    BridgeSession.Send(output, new { v = 1, challenge = session.Ticket, finding = result?.Finding.ToString(),
                        total = result?.Total, pending = result?.Pending, completed = result?.Completed, attention = result?.Attention });
                    return session.Ticket == null ? null : BridgeSession.Receive(input);
                });
                var data = await step.WaitAsync(remaining < TimeSpan.FromSeconds(3) ? remaining : TimeSpan.FromSeconds(3));
                if (clock.Elapsed >= budget) return 1;
                if (data == null) return 0;
                result = session.Accept(data, clock.Elapsed);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // EOF, malformed input and timeout never imply that downloads finished.
            return 1;
        }
    }
}
