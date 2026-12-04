using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace Products.API.Auth;

public static class AuthExtensions
{
  public static IServiceCollection AddPdvAuth(this IServiceCollection services, IConfiguration configuration)
  {
    services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));

    // Resolved lazily so the signing key is validated when the host starts (and tests can override configuration).
    services.AddSingleton(provider => new AuthSettings(
      provider.GetRequiredService<IOptions<AuthOptions>>().Value,
      provider.GetRequiredService<IHostEnvironment>().IsDevelopment()));
    services.AddSingleton<ClientRegistry>();
    services.AddSingleton<TokenService>();
    services.AddSingleton<LoginThrottle>();
    //services.AddHostedService<AuthBootstrapService>();

    services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer();
    services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<AuthSettings>((options, settings) =>
            {
              // Keep claim names exactly as issued ("role", "sub", ...) instead of mapping them to legacy WS-* URIs.
              options.MapInboundClaims = false;
              options.TokenValidationParameters = new TokenValidationParameters
              {
                ValidateIssuer = true,
                ValidIssuer = settings.Options.Issuer,
                ValidateAudience = true,
                ValidAudience = settings.Options.Audience,
                ValidateIssuerSigningKey = true,
                IssuerSigningKey = settings.SigningKey,
                // Pinning the algorithm rules out algorithm-confusion attacks.
                ValidAlgorithms = new[] { SecurityAlgorithms.HmacSha256 },
                RequireSignedTokens = true,
                RequireExpirationTime = true,
                ValidateLifetime = true,
                ClockSkew = TimeSpan.FromSeconds(30),
                NameClaimType = "name",
                RoleClaimType = "role",
              };
            });

    services.AddAuthorization(options =>
    {
      options.AddPolicy(Policies.Staff, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.IsStaff()));

      options.AddPolicy(Policies.Administrator, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.IsAdministrator()));

      options.AddPolicy(Policies.CommerceRead, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.IsStaff() || context.User.HasScope(Scopes.CommerceRead)));

      options.AddPolicy(Policies.BillsWrite, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.IsAdministrator() || context.User.HasScope(Scopes.BillsWrite)));

      options.AddPolicy(Policies.CertificateRead, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => context.User.IsAdministrator() || context.User.HasScope(Scopes.CertificateRead)));

      // Secure by default: anything not explicitly opened up requires a signed-in member of staff.
      options.FallbackPolicy = options.GetPolicy(Policies.Staff);
    });

    return services;
  }

  public static void MapOAuthEndpoints(this WebApplication app)
  {
    app.MapGet("/connect/authorize", OAuthAPI.ShowLogin).AllowAnonymous().ExcludeFromDescription();
    app.MapPost("/connect/authorize", OAuthAPI.Login).AllowAnonymous().ExcludeFromDescription();
    app.MapPost("/connect/token", OAuthAPI.Token).AllowAnonymous();
    app.MapPost("/connect/revoke", OAuthAPI.Revoke).AllowAnonymous();
    app.MapGet("/connect/userinfo", OAuthAPI.UserInfo).RequireAuthorization(Policies.Staff);
  }
}