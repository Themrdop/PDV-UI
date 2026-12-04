using AzureServiceBus;
using Microsoft.OpenApi.Models;
using Products.API.Auth;
using RabbitMQHandler;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCors(p => p.AddPolicy("corsapp", builder =>
    {
      builder.WithOrigins("*").AllowAnyMethod().AllowAnyHeader();
    }));

builder.Services.AddCors();

builder.Host.ConfigureLogging(logging =>
{
  logging.ClearProviders();
  logging.AddConsole();
});

builder.Services.AddSingleton<IProductsRepository, ProductsRepository>();
builder.Services.AddSingleton<IBillRepository, BillRepository>();
builder.Services.AddSingleton<ICommerceInformationRepository, CommerceInformationRepository>();
builder.Services.AddSingleton<IUserRepository, UserRepository>();
builder.Services.AddSingleton<IGrantRepository, GrantRepository>();
builder.Services.AddSingleton<IComboRepository, ComboRepository>();
builder.Services.AddSingleton<IClientRepository, ClientRepository>();
builder.Services.AddSingleton<IAzureServicesBusHandler, AzureServicesBusHandler>();

#if DEBUG 
builder.Configuration.AddJsonFile("appsettings.Development.json", false, true);
#else
builder.Configuration.AddJsonFile("appsettings.json", false, true);
#endif


var mongoUri = builder.Configuration["MongoUri"];
if (!string.IsNullOrWhiteSpace(mongoUri))
{
  builder.Services.AddSingleton(new DataBaseImplementation(mongoUri!));
}

builder.Services.AddSingleton<IMessageQueue>(new Func<IServiceProvider, IMessageQueue>(provider =>
{
  var configuration = provider.GetRequiredService<IConfiguration>();
  var hostName = configuration["RabbitMQ:HostName"];
  return new MessageQueue(hostName!);
}));

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient();
builder.Services.AddPdvAuth(builder.Configuration);

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
  c.SwaggerDoc("v1", new() { Title = "Products API", Version = "v1" });
  c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
  {
    Type = SecuritySchemeType.Http,
    Scheme = "bearer",
    BearerFormat = "JWT",
    Description = "Access token issued by /connect/token (authorization code + PKCE or client credentials)."
  });
  c.AddSecurityRequirement(new OpenApiSecurityRequirement
  {
    {
      new OpenApiSecurityScheme { Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" } },
      Array.Empty<string>()
    }
  });
});

var app = builder.Build();

app.UseSwagger();
app.UseSwaggerUI();

// CORS has to run before authentication so preflight requests (which never carry a token) are answered directly.
app.UseCors("corsapp");
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => "I'm alive!").AllowAnonymous();

app.ConfigureApi();
app.MapOAuthEndpoints();

app.Run();

// Makes the entry point visible to WebApplicationFactory in the integration tests.
public partial class Program { }