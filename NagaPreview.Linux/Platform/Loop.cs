using System.Runtime.InteropServices;
using NagaPreview.Linux.Native;
using NagaPreview.Services;

namespace NagaPreview.Linux.Platform;

// Everything runs on GTK's main loop: timers, X events from Naga Preview's own connection, and GTK itself.
// Nothing touches X or GTK from any other thread.
internal static unsafe class Loop
{
    private static readonly Dictionary<nint, Action> Timers = new();
    private static readonly Dictionary<nint, uint> Sources = new();
    private static readonly Queue<Action> Posted = new();
    private static readonly object PostedLock = new();
    private static nint _next = 1;
    private static Action<X.XEvent>? _handler;
    private static bool _idleQueued;

    public static Action<string, Exception>? OnError { get; set; }

    public static void Report(string where, Exception e)
    {
        Console.Error.WriteLine($"[{DateTime.Now:HH:mm:ss}] {where}: {e}");
        try { OnError?.Invoke(where, e); } catch (Exception) { }
    }

    // Repeats every `milliseconds` until cancelled. Errors are logged and the timer keeps running.
    public static nint Every(int milliseconds, Action action)
    {
        var id = _next++;
        Timers[id] = action;
        Sources[id] = Gtk.g_timeout_add((uint)Math.Max(1, milliseconds), &Tick, id);
        return id;
    }

    public static void Cancel(nint id)
    {
        if (id == 0 || !Timers.Remove(id)) return;
        if (Sources.Remove(id, out var source)) Gtk.g_source_remove(source);
    }

    public static nint Once(int milliseconds, Action action)
    {
        nint id = 0;
        id = Every(milliseconds, () => { Cancel(id); action(); });
        return id;
    }

    // Safe from any thread: runs the action on the main loop.
    public static void Post(Action action)
    {
        lock (PostedLock)
        {
            Posted.Enqueue(action);
            if (_idleQueued) return;
            _idleQueued = true;
        }
        Gtk.g_idle_add(&RunPosted, 0);
    }

    [UnmanagedCallersOnly]
    private static int RunPosted(nint _)
    {
        while (true)
        {
            Action action;
            lock (PostedLock)
            {
                if (Posted.Count == 0) { _idleQueued = false; return 0; }
                action = Posted.Dequeue();
            }
            try { action(); } catch (Exception e) when (!CrashLog.IsFatal(e)) { Report("posted task", e); }
        }
    }

    [UnmanagedCallersOnly]
    private static int Tick(nint id)
    {
        if (!Timers.TryGetValue(id, out var action)) return 0;
        try { action(); }
        catch (Exception e) when (!CrashLog.IsFatal(e)) { Report("timer", e); }
        Pump();
        return Timers.ContainsKey(id) ? 1 : 0;
    }

    public static void WatchX(Action<X.XEvent> handler)
    {
        _handler = handler;
        Gtk.g_unix_fd_add(X.XConnectionNumber(XConn.Display), 1 /* G_IO_IN */, &OnReadable, 0);
    }

    // Also run after every timer: a round trip can queue events without the socket becoming readable again.
    public static void Pump()
    {
        if (_handler == null || XConn.Display == 0) return;
        X.XEvent e;
        for (int guard = 0; guard < 4000 && X.XPending(XConn.Display) > 0; guard++)
        {
            X.XNextEvent(XConn.Display, &e);
            try { _handler(e); }
            catch (Exception error) when (!CrashLog.IsFatal(error)) { Report("X event", error); }
        }
        XConn.Flush();
    }

    [UnmanagedCallersOnly]
    private static int OnReadable(int fd, int condition, nint data)
    {
        Pump();
        return 1;
    }
}
