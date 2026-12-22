namespace ChudoObuv.Models;

public record Product(int Id, string Name, string Manufacturer,
    string Category, string Composition, string ImageName,
    decimal Price, long Pairs, bool HasDiscount, string Description)
{
    public bool LowStock => Pairs <= 3;

    public decimal FinalPrice => HasDiscount
        ? Math.Round(Price * 0.75m, 2, MidpointRounding.AwayFromZero)
        : Price;
}
