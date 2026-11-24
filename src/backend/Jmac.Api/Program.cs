using System.Reflection;
using System.Text.Json.Serialization;
using Jmac.Api;
using Jmac.Api.Auth;
using Jmac.Api.Local;
using Jmac.Infrastructure.Files;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Ai;
using Jmac.Modules.Cv;
using Jmac.Modules.Identity;
using Jmac.Modules.Identity.Persistence;
using Jmac.Modules.Offers;
using Jmac.Modules.Profile;
using Jmac.Modules.Sync;
using Jmac.ServiceDefaults;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddAzureBlobServiceClient("blobs", settings => settings.DisableHealthChecks = true);
builder.AddFileStorage();

builder.AddIdentityModule();
builder.AddOffersModule();
builder.AddProfileModule();
builder.AddCvModule();
builder.AddSyncModule();
builder.AddAiModule();

builder.Services.AddHealthChecks()
    .AddDbContextCheck<IdentityDbContext>("database", tags: [ServiceDefaultsExtensions.DatabaseTag]);

// The build writes the OpenAPI document by starting the app without configuration (GetDocument.Insider).
var generatingDocument = Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";
var localMode = builder.Environment.IsLocal();

var authOptions = builder.Services.AddOptions<AuthOptions>()
    .Bind(builder.Configuration.GetSection(AuthOptions.SectionName))
    .ValidateDataAnnotations();
if (!generatingDocument && !localMode)
{
    authOptions.ValidateOnStart();
}

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var auth = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
        options.Authority = localMode ? null : auth.Authority;
        options.Audience = localMode && string.IsNullOrWhiteSpace(auth.Audience)
            ? LocalTokenIssuer.DefaultAudience
            : auth.Audience;
        options.MapInboundClaims = false;
        options.TokenValidationParameters.NameClaimType = "name";
    });
builder.Services.AddAuthorization();

if (localMode)
{
    builder.AddLocalIdentity();
    builder.AddLocalNetwork();
}

var developmentSignIn = DevelopmentSignIn.IsEnabled(builder);
if (developmentSignIn)
{
    builder.Services.AddDevelopmentSignIn();
}

// The SPA (Static Web Apps) and the browser extension call the API from other origins.
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
builder.Services.AddCors(options => options.AddDefaultPolicy(policy => policy
    .WithOrigins(allowedOrigins)
    .AllowAnyMethod()
    .WithHeaders("Authorization", "Content-Type", "If-Match", "Idempotency-Key")
    .WithExposedHeaders("ETag", "Location", "Retry-After")
    .SetPreflightMaxAge(TimeSpan.FromHours(1))));

builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options =>
{
    options.SerializerOptions.Converters.Add(new JsonStringEnumConverter());
    // Numbers are numbers: no quoted numbers in requests, and a clean contract for generated clients.
    options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict;
});
builder.Services.AddOpenApi(options => options.NormalizeLineEndings());

var app = builder.Build();

// `--migrate` applies database migrations and the row-level security policy, then exits.
// Production runs it as a one-off job with the migration identity before a new revision starts.
if (args.Contains("--migrate", StringComparer.Ordinal))
{
    await app.Services.GetRequiredService<DatabaseInitializer>().InitializeAsync(CancellationToken.None);
    return;
}

if (app.Configuration.GetValue<bool>("Database:MigrateOnStartup"))
{
    await app.Services.GetRequiredService<DatabaseInitializer>().InitializeAsync(CancellationToken.None);
}

if (localMode && !generatingDocument)
{
    await app.Services.GetRequiredService<LocalIdentityInitializer>().InitializeAsync(CancellationToken.None);
}

app.UseSecurityHeaders();
app.UseExceptionHandler();
app.UseStatusCodePages();
if (localMode)
{
    app.UseLocalNetwork();
}

if (!app.Environment.IsDevelopment() && !localMode)
{
    app.UseHsts();
}

app.UseCors();
app.UseAuthentication();
app.UseCurrentUser();
app.UseAuthorization();
app.UseRateLimiter();

// The local edition answers only what its clients need: no anonymous API description.
if (!localMode)
{
    app.MapOpenApi();
}
if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference();
}

app.MapDefaultEndpoints();

var api = app.MapGroup("/api/v1");
api.MapIdentityEndpoints();
api.MapOffersEndpoints();
api.MapProfileEndpoints();
api.MapCvEndpoints();
api.MapSyncEndpoints();
api.MapAiEndpoints();
if (localMode)
{
    api.MapLocalIdentityEndpoints();
    api.MapLocalNetworkEndpoints();
}

if (developmentSignIn)
{
    api.MapDevelopmentSignIn();
}

if (localMode)
{
    await app.RunLocalAsync();
}
else
{
    await app.RunAsync();
}
