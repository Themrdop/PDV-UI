using System.Security.Claims;

namespace Products.API.Auth;

public static class Scopes
{
  public const string Api = "api";
  public const string CommerceRead = "commerce:read";
  public const string BillsWrite = "bills:write";
  public const string CertificateRead = "certificate:read";
}

public static class Policies
{
  /// <summary>
  /// Signed-in staff (Administrador or Dependiente). It is also the fallback policy, so every endpoint is protected by default.
  /// </summary>
  public const string Staff = "Staff";
  public const string Administrator = "Administrator";

  // Endpoints the background services (e-invoicing, mail) call with a client_credentials token.
  public const string CommerceRead = "CommerceRead";
  public const string BillsWrite = "BillsWrite";
  public const string CertificateRead = "CertificateRead";
}

public static class PrincipalExtensions
{
  public static bool HasScope(this ClaimsPrincipal user, string scope) =>
    user.FindAll("scope").Any(claim => claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(scope, StringComparer.Ordinal));

  public static bool IsStaff(this ClaimsPrincipal user) =>
    user.HasScope(Scopes.Api) && (user.IsInRole(Roles.Administrator) || user.IsInRole(Roles.Cashier));

  public static bool IsAdministrator(this ClaimsPrincipal user) =>
    user.HasScope(Scopes.Api) && user.IsInRole(Roles.Administrator);
}