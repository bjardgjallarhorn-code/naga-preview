namespace NagaPreview.Services;

public static class ClientActivator
{
    // Brings an EVE client to the front, restoring it first if it is minimized.
    public static void Activate(nint handle)
    {
        if (handle == 0 || !Native.IsWindow(handle)) return;
        if (Native.IsIconic(handle)) Native.ShowWindow(handle, Native.SwRestore);
        Native.SetForegroundWindow(handle);
    }
}
