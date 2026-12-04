using System.Net;

namespace Products.API.Auth;

/// <summary>
/// Server-rendered login page shown by the authorization endpoint. Every dynamic value is HTML-encoded and the
/// page has no external resources, so it can be served with a strict Content-Security-Policy.
/// </summary>
internal static class LoginPage
{
  public static string Render(AuthorizeRequest request, string? error = null)
  {
    var message = string.IsNullOrEmpty(error) ? string.Empty : $"""<p class="error" role="alert">{Encode(error)}</p>""";

    return Layout($$"""
      <h1>Iniciar sesión</h1>
      {{message}}
      <form method="post" action="authorize">
        {{Hidden("client_id", request.ClientId)}}
        {{Hidden("redirect_uri", request.RedirectUri)}}
        {{Hidden("response_type", request.ResponseType)}}
        {{Hidden("scope", request.Scope)}}
        {{Hidden("state", request.State)}}
        {{Hidden("code_challenge", request.CodeChallenge)}}
        {{Hidden("code_challenge_method", request.CodeChallengeMethod)}}
        <label>Correo
          <input type="email" name="username" autocomplete="username" maxlength="256" required autofocus>
        </label>
        <label>Contraseña
          <input type="password" name="password" autocomplete="current-password" maxlength="256" required>
        </label>
        <button type="submit">Ingresar</button>
      </form>
      """);
  }

  public static string RenderError(string message) =>
    Layout($"""
      <h1>No se pudo iniciar sesión</h1>
      <p class="error" role="alert">{Encode(message)}</p>
      """);

  private static string Hidden(string name, string value) =>
    $"""<input type="hidden" name="{name}" value="{Encode(value)}">""";

  private static string Encode(string value) => WebUtility.HtmlEncode(value);

  private static string Layout(string body) => $$"""
    <!DOCTYPE html>
    <html lang="es">
    <head>
      <meta charset="utf-8">
      <meta name="viewport" content="width=device-width, initial-scale=1">
      <title>PDV - Iniciar sesión</title>
      <style>
        * { box-sizing: border-box; }
        body { margin: 0; min-height: 100vh; display: flex; align-items: center; justify-content: center;
               background: #f9fafb; color: #202124; font-family: -apple-system, BlinkMacSystemFont, "Segoe UI", Roboto, sans-serif; }
        main { width: 100%; max-width: 380px; padding: 32px; background: #fff; border: 1px solid #edf0f3;
               border-radius: 8px; box-shadow: 0 2px 8px rgba(0, 0, 0, .06); }
        h1 { margin: 0 0 24px; font-size: 22px; font-weight: 500; text-align: center; }
        label { display: block; margin-bottom: 16px; font-size: 14px; font-weight: 600; }
        input[type=email], input[type=password] { display: block; width: 100%; height: 44px; margin-top: 6px; padding: 6px 12px;
               font-size: 16px; border: 1px solid #ccc; border-radius: 4px; }
        input:focus { outline: none; border-color: #1a73e8; box-shadow: 0 0 0 .2rem rgba(26, 115, 232, .25); }
        button { width: 100%; height: 44px; font-size: 16px; color: #fff; background: #1a73e8; border: 0; border-radius: 4px; cursor: pointer; }
        button:hover { background: #1155cc; }
        .error { margin: 0 0 16px; padding: 10px 12px; font-size: 14px; color: #842029; background: #f8d7da;
                 border: 1px solid #f5c2c7; border-radius: 4px; }
      </style>
    </head>
    <body>
      <main>
        {{body}}
      </main>
    </body>
    </html>
    """;
}