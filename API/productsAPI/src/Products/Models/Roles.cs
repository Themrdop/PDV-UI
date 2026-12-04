namespace Products.Models
{
  public static class Roles
  {
    public const string Administrator = "Administrador";
    public const string Cashier = "Dependiente";

    public static readonly IReadOnlyList<string> All = new[] { Administrator, Cashier };

    public static bool IsValid(string? role) => role is not null && All.Contains(role, StringComparer.Ordinal);
  }
}