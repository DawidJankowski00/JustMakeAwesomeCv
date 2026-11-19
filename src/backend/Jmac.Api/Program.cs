using Jmac.Api;
using Jmac.Api.Endpoints;
using Jmac.Infrastructure.Persistence;
using Jmac.ServiceDefaults;
using Jmac.SharedKernel;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();

builder.AddSqlServerDbContext<JmacDbContext>("jmacdb", settings => settings.DisableHealthChecks = true);
builder.Services.AddHealthChecks()
    .AddDbContextCheck<JmacDbContext>("database", tags: [ServiceDefaultsExtensions.DatabaseTag]);

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IIdGenerator, UuidV7IdGenerator>();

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
builder.Services.AddOpenApi();

var app = builder.Build();

app.UseExceptionHandler();
app.UseStatusCodePages();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
if (app.Environment.IsDevelopment())
{
    app.MapScalarApiReference();
}

app.MapDefaultEndpoints();

app.MapGroup("/api/v1")
    .WithTags("Account")
    .MapMeEndpoints();

await app.RunAsync();
