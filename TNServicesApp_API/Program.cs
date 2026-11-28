using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using TNServicesApp_API.Common.Modules;
using TNServicesApp_API.Common.Realtime;
using TNServicesApp_API.Common.Security;
using TNServicesApp_API.Domains.Education;

var builder = WebApplication.CreateBuilder(args);

// Kestrel: small default body limit (uploads raise it per endpoint), no Server header
builder.WebHost.ConfigureKestrel(o =>
{
    o.AddServerHeader = false;
    o.Limits.MaxRequestBodySize = 1 * 1024 * 1024;
    o.Limits.MaxRequestHeadersTotalSize = 32 * 1024;
});

// ── Shared platform (auth, security, realtime, mail, storage, master data) ──
builder.Services.AddCommonServices(builder.Configuration, builder.Environment);

// ── Business domains: add one line per new domain ──
builder.Services.AddDomainModules(builder.Configuration,
    new EducationModule());

if (builder.Environment.IsDevelopment())
{
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen();
}

var app = builder.Build();

app.UseAppSecurity();       // forwarded headers → errors → headers → HTTPS → CORS → authN → rate limit → authZ
app.UseResponseCompression();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.MapControllers();
app.MapHub<NotificationHub>(NotificationHub.Path);
app.MapHealthChecks("/health", new HealthCheckOptions { ResponseWriter = (ctx, r) => ctx.Response.WriteAsync(r.Status.ToString()) })
   .AllowAnonymous()
   .DisableRateLimiting();

app.Run();
