using System.Runtime.InteropServices;
using System.Text.Json;
using BTM.Core;

namespace BTM.App;

// Windows SDK mmdeviceapi.h / audiopolicy.h. Read state and process ID only, on an MTA thread.
internal static class AudioActivity
{
    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Devices { void EnumAudioEndpoints(int flow, uint mask, out Collection devices); }
    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Collection { void GetCount(out uint count); void Item(uint index, out Device device); }
    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Device { void Activate(ref Guid iid, uint context, nint args, out Manager manager); }
    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Manager
    {
        void SkipControl(); void SkipVolume();
        void GetSessionEnumerator(out Sessions sessions);
    }
    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Sessions { void GetCount(out int count); void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session); }
    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface Session
    {
        void GetState(out int state);
        void Skip1(); void Skip2(); void Skip3(); void Skip4(); void Skip5(); void Skip6();
        void Skip7(); void Skip8(); void Skip9(); void Skip10();
        [PreserveSig] int GetProcessId(out uint pid);
    }

    private static int busy;
    internal static TaskEvidence Probe(HashSet<int> ids)
    {
        if (Interlocked.Exchange(ref busy, 1) != 0) return new(AudioFact.Unknown);
        try { return Read(ids); }
        finally { Volatile.Write(ref busy, 0); }
    }

    internal static void RequireNoActiveAudio(DeskRow row)
    {
        // Called before the final independent identity and ticket checks, never instead of them.
        var ids = row.Pins.Select(p => p.Id).ToHashSet();
        // A stalled COM provider cannot keep a dispatch alive. A late result has no callback.
        var fact = Task.Run(() => Probe(ids)).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
        if (fact.Protect) throw new InvalidOperationException(fact.Summary);
        CatalogKeep.RequireUnchanged(row);
    }

    private static TaskEvidence Read(HashSet<int> ids)
    {
        bool complete = true;
        var match = new bool[2];
        if (ids.Count == 0 || ids.Any(id => id <= 0) || Thread.CurrentThread.GetApartmentState() != ApartmentState.MTA)
            return new(AudioFact.Unknown);
        var type = Type.GetTypeFromCLSID(new Guid("BCDE0395-E52F-467C-8E3D-C4579291692E"), true)!;
        var devices = (Devices)Activator.CreateInstance(type)!;
        try
        {
            for (int flow = 0; flow < 2; flow++)
            {
                devices.EnumAudioEndpoints(flow, 1, out var list);
                try
                {
                    list.GetCount(out uint count);
                    if (count > 32) return new(AudioFact.Unknown);
                    for (uint i = 0; i < count; i++)
                    {
                        list.Item(i, out var device);
                        try { Inspect(device, ids, ref match[flow], ref complete); }
                        catch (COMException) { complete = false; }
                        finally { Marshal.ReleaseComObject(device); }
                    }
                }
                finally { Marshal.ReleaseComObject(list); }
            }
        }
        finally { Marshal.ReleaseComObject(devices); }
        return TaskEvidence.Assess(match[0], match[1], complete, true);
    }

    private static void Inspect(Device device, HashSet<int> ids, ref bool active, ref bool complete)
    {
        Guid iid = typeof(Manager).GUID;
        device.Activate(ref iid, 1, 0, out var manager);
        try
        {
            manager.GetSessionEnumerator(out var sessions);
            try
            {
                sessions.GetCount(out int count);
                if (count is < 0 or > 256) { complete = false; return; }
                for (int i = 0; i < count; i++)
                {
                    sessions.GetSession(i, out var raw);
                    try
                    {
                        var session = (Session)raw;
                        session.GetState(out int state);
                        if (state is 0 or 2) continue;
                        if (state != 1) { complete = false; continue; }
                        int status = session.GetProcessId(out uint pid);
                        bool? belongs = TaskEvidence.MatchesSession(status, pid, ids);
                        if (belongs == null) complete = false;
                        else if (belongs.Value) active = true;
                    }
                    finally { Marshal.ReleaseComObject(raw); }
                }
            }
            finally { Marshal.ReleaseComObject(sessions); }
        }
        finally { Marshal.ReleaseComObject(manager); }
    }

    internal static TaskEvidence Check(DeskRow row)
    {
        try
        {
            if (!row.Current || QuietReview.Compare(row.Pins, CatalogRuntime.Refresh(row).Pins) != "same-sample")
                return new(AudioFact.Unknown);
            var result = Probe(row.Pins.Select(p => p.Id).ToHashSet());
            return QuietReview.Compare(row.Pins, CatalogRuntime.Refresh(row).Pins) == "same-sample" ? result : new(AudioFact.Unknown);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return new(AudioFact.Unknown); }
    }

    internal static int Report(string id)
    {
        using var writer = new StreamWriter(Console.OpenStandardOutput());
        TaskEvidence result;
        try
        {
            var profile = CatalogRuntime.Load().Profiles.Single(p => p.Id == id);
            result = Task.Run(() => Check(CatalogRuntime.Inspect(profile))).WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
        }
        catch (Exception e) when (e is not OutOfMemoryException) { result = new(AudioFact.Unknown); }
        writer.WriteLine(JsonSerializer.Serialize(new { audio = result.Audio.ToString(), result.Protect, result.ActionAuthorized }));
        return result.Audio == AudioFact.Unknown ? 1 : 0;
    }
}
