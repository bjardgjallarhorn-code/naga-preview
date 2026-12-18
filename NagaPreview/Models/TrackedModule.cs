namespace NagaPreview.Models;

// A module (or whole module group) shown as an icon on one character's preview.
public sealed class TrackedModule
{
    public string Key { get; set; } = "";          // catalogue key: "t:<typeID>" or "g:<group>"
    public string Name { get; set; } = "";
    public string Label { get; set; } = "";        // icon text, up to 4 characters
    public string Color { get; set; } = "#FF9E3D";
    public int ActiveSeconds { get; set; } = 10;    // icon stays lit this long after each log line
    public bool WarnIfInactive { get; set; }
    public int WarnSeconds { get; set; } = 15;      // flash red after this long with nothing in the log
}
