namespace OrderGenerator.Domain;

public sealed record OrderInput(string Symbol, string Side, int Quantity, decimal Price);
