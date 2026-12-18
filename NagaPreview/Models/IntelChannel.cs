namespace NagaPreview.Models;

// An intel chat channel to watch, by its name as shown in EVE (e.g. "I. Ftn Intel").
public sealed class IntelChannel
{
    public string Name { get; set; } = "";
    public bool Enabled { get; set; } = true;
}
