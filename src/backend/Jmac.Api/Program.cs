using System.Text.Json.Serialization;
using Jmac.Api;
using Jmac.Infrastructure.Files;
using Jmac.Infrastructure.Persistence;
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

builder.Services.AddHealthChecks()
    .AddDbContextCheck<IdentityDbContext>("database", tags: [ServiceDefaultsExtensions.DatabaseTag]);

builder.Services.AddOptions<AuthOptions>()
    .Bind(builder.Configuration.GetSection(AuthOptions.SectionName))
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var auth = builder.Configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
        options.Authority = auth.Authority;
        options.Audience = auth.Audience;
        options.MapInboundClaims = false;
        options.TokenValidationParameters.NameClaimType = "name";
    });
builder.Services.AddAuthorization();

builder.Services.AddProblemDetails();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();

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

app.UseExceptionHandler();
app.UseStatusCodePages();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseAuthentication();
app.UseCurrentUser();
app.UseAuthorization();

app.MapOpenApi();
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

await app.RunAsync();
