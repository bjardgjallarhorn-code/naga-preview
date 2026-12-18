namespace NagaPreview.Models;
public sealed record EveClient(nint Handle, uint ProcessId, string Title)
{
    public bool IsLoggedIn => Title.StartsWith("EVE - ", StringComparison.OrdinalIgnoreCase) && Title.Length > 6;
    public string DisplayName => IsLoggedIn ? Title[6..] : Title;
    // Character name survives client restarts; PID is only used before a character is logged in.
    public string Key => IsLoggedIn ? "char:" + DisplayName : $"pid:{ProcessId}";
}
