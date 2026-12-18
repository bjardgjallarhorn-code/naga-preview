namespace NagaPreview.Models;

public sealed class ShipProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "New ship";
    public string ShipType { get; set; } = "";
    public double ShieldHp { get; set; } = 1000;
    public double ArmorHp { get; set; } = 1000;
    public double HullHp { get; set; } = 1000;
    public int ShieldThreshold { get; set; } = 30;
    public int ArmorThreshold { get; set; } = 40;
    public int HullThreshold { get; set; } = 75;
    public override string ToString() => string.IsNullOrWhiteSpace(ShipType) ? Name : $"{Name} ({ShipType})";
}
