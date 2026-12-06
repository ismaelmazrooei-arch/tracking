using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using Serilog;
using Serilog.Formatting.Compact;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Repositories;
using VisitorTracking.Api.Services;
using StackExchange.Redis;
using System.Net;
using System.Threading.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSerilog((services, logger) =>
{
    logger.ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext();

    if (builder.Environment.IsDevelopment())
        logger.WriteTo.Console();
    else
        logger.WriteTo.Console(new RenderedCompactJsonFormatter());
});

if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Postgres")))
    throw new InvalidOperationException("ConnectionStrings:Postgres is missing. Configure it with user-secrets or an environment variable.");
if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("Valkey")))
    throw new InvalidOperationException("ConnectionStrings:Valkey is missing. Configure it with user-secrets or an environment variable.");

var jwtKey = builder.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(jwtKey) || System.Text.Encoding.UTF8.GetByteCount(jwtKey) < 32)
    throw new InvalidOperationException("Jwt:Key must be configured with at least 32 UTF-8 bytes via a secret store or environment variable.");
if (string.IsNullOrWhiteSpace(builder.Configuration["Jwt:Issuer"]) ||
    string.IsNullOrWhiteSpace(builder.Configuration["Jwt:Audience"]))
    throw new InvalidOperationException("Jwt:Issuer and Jwt:Audience must be configured.");

// DbContext
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("Postgres"),
        x => x.UseNetTopologySuite()
    ));
// ثبت سرویس‌ها
builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IZoneRepository, ZoneRepository>();
builder.Services.AddScoped<ZoneService>();
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<FieldVisibility>();
builder.Services.AddScoped<IFieldRosterRepository, FieldRosterRepository>();
builder.Services.AddScoped<FieldRosterService>();
builder.Services.AddScoped<TrackingRepository>();
builder.Services.AddScoped<TrackingService>();
builder.Services.AddScoped<ShiftScheduleService>();
builder.Services.AddScoped<VisitRepository>();
builder.Services.AddScoped<VisitService>();
builder.Services.AddSingleton<IRouteEstimator, GeographicRouteEstimator>();
builder.Services.AddScoped<NotificationRepository>();
builder.Services.AddScoped<SettingsRepository>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<ReportRepository>();
builder.Services.AddHostedService<NotificationSignalWorker>();
builder.Services.AddHostedService<TrackingProjectionWorker>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<SessionService>();
builder.Services.AddScoped<SecurityAdministrationService>();
builder.Services.AddScoped<IAuthorizationHandler, PermissionHandler>();
builder.Services.AddAuthorization(options =>
{
    foreach (var permission in Permissions.All)
        options.AddPolicy(permission, policy =>
        {
            policy.RequireAuthenticatedUser().AddRequirements(new PermissionRequirement(permission));
            if (permission is Permissions.ZonesCreate or Permissions.ZonesUpdate or Permissions.ZonesDelete)
                policy.RequireAssertion(context => !FieldScope.FromPrincipal(context.User).IsRestricted);
        });
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("authentication", context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 30, Window = TimeSpan.FromMinutes(1), QueueLimit = 0
        }));
});

builder.Services.AddControllers(options => options.Filters.Add<ApiResponseFilter>());
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition(SwaggerAuthorizationFilter.SchemeName, new OpenApiSecurityScheme
    {
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });
    options.OperationFilter<SwaggerAuthorizationFilter>();
    options.DocumentFilter<SwaggerAuthorizationFilter>();
});
builder.Services.AddSignalR();
builder.Services.AddHealthChecks()
    .AddCheck<PostgresHealthCheck>("postgres", timeout: TimeSpan.FromSeconds(5))
    .AddCheck<ValkeyHealthCheck>("valkey", timeout: TimeSpan.FromSeconds(5));


var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>()
    ?? (builder.Environment.IsDevelopment() ? ["http://localhost:4200", "http://localhost:5026"] : []);
const string BrowserOrigins = "BrowserOrigins";
builder.Services.AddCors(options =>
{
    options.AddPolicy(BrowserOrigins, policy => policy.WithOrigins(allowedOrigins)
        .AllowAnyHeader().AllowAnyMethod().AllowCredentials());
});




// ... بالای فایل ...
builder.Services.AddSingleton<IConnectionMultiplexer>(sp =>
{
    var configuration = ConfigurationOptions.Parse(builder.Configuration.GetConnectionString("Valkey")!, true);
    return ConnectionMultiplexer.Connect(configuration);
});

// تنظیمات JWT
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new Microsoft.IdentityModel.Tokens.TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = builder.Configuration["Jwt:Issuer"],
            ValidAudience = builder.Configuration["Jwt:Audience"],
            ClockSkew = TimeSpan.FromSeconds(30),
            IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                System.Text.Encoding.UTF8.GetBytes(jwtKey))
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"];
                var path = context.HttpContext.Request.Path;
                if (!string.IsNullOrEmpty(token) &&
                    (path.StartsWithSegments("/hubs/tracking") || path.StartsWithSegments("/hubs/notifications")))
                    context.Token = token;
                return Task.CompletedTask;
            },
            OnTokenValidated = async context =>
            {
                var sessions = context.HttpContext.RequestServices.GetRequiredService<SessionService>();
                if (!await sessions.IsCurrentAsync(context.Principal, context.HttpContext.RequestAborted))
                    context.Fail("Session is no longer active.");
            }
        };
    });

var trustedProxy = builder.Configuration["ReverseProxy:TrustedAddress"];
if (!string.IsNullOrWhiteSpace(trustedProxy))
{
    if (!IPAddress.TryParse(trustedProxy, out var address))
        throw new InvalidOperationException("ReverseProxy:TrustedAddress must be an IP address.");
    builder.Services.Configure<ForwardedHeadersOptions>(options =>
    {
        options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
        options.KnownProxies.Add(address);
    });
}

var app = builder.Build();

if (!string.IsNullOrWhiteSpace(trustedProxy))
    app.UseForwardedHeaders();

var bootstrapUsername = builder.Configuration["BootstrapAdmin:Username"];
var bootstrapPassword = builder.Configuration["BootstrapAdmin:Password"];
var bootstrapRole = builder.Configuration["BootstrapAdmin:Role"] ?? "Admin";
if (!string.IsNullOrWhiteSpace(bootstrapUsername) || !string.IsNullOrWhiteSpace(bootstrapPassword))
{
    if (string.IsNullOrWhiteSpace(bootstrapUsername))
        throw new InvalidOperationException("BootstrapAdmin:Username is required when configuring the initial administrator.");
    if (bootstrapUsername.Length is < 3 or > 100)
        throw new InvalidOperationException("BootstrapAdmin:Username must contain 3-100 characters.");
    if (string.IsNullOrWhiteSpace(bootstrapPassword))
        throw new InvalidOperationException("BootstrapAdmin:Password is empty. Set it again using dotnet user-secrets.");
    if (bootstrapPassword.Length < 12)
        throw new InvalidOperationException("BootstrapAdmin:Password must contain at least 12 characters.");
    if (!Permissions.IsAdministrator(bootstrapRole))
        throw new InvalidOperationException("BootstrapAdmin:Role must be Admin or SuperAdmin.");

    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    if (!await db.Users.AnyAsync(user => user.Role == "Admin" || user.Role == "SuperAdmin"))
    {
        if (await db.Users.AnyAsync(user => user.Username == bootstrapUsername))
            throw new InvalidOperationException("BootstrapAdmin username already belongs to a non-admin user.");

        var administrator = new VisitorTracking.Api.Models.User
        {
            Username = bootstrapUsername,
            FullName = "System Administrator",
            Role = bootstrapRole,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(bootstrapPassword)
        };
        db.Users.Add(administrator);
        db.SecurityAudits.Add(new VisitorTracking.Api.Models.SecurityAudit
        {
            TargetId = administrator.Id, Action = "account.bootstrapped", Detail = administrator.Role
        });
        await db.SaveChangesAsync();
        app.Logger.LogInformation("Initial administrator account created from BootstrapAdmin secrets.");
    }
}

app.UseExceptionHandler(errorApp => errorApp.Run(async context =>
{
    const int statusCode = StatusCodes.Status500InternalServerError;
    const string message = "An unexpected error occurred.";
    context.Response.StatusCode = statusCode;
    if (ApiResponse.IsVersioned(context.Request))
    {
        await context.Response.WriteAsJsonAsync(ApiResponse.Create(context, statusCode, message: message));
        return;
    }

    await Results.Problem(statusCode: statusCode, title: message).ExecuteAsync(context);
}));

app.UseCors(BrowserOrigins);
if (!app.Environment.IsDevelopment())
    app.UseHsts();
app.Use(async (context, next) =>
{
    context.Response.Headers.XContentTypeOptions = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next(context);
});
app.UseWhen(context => ApiResponse.IsVersioned(context.Request), versioned =>
    versioned.UseStatusCodePages(status =>
    {
        var context = status.HttpContext;
        var statusCode = context.Response.StatusCode;
        return context.Response.WriteAsJsonAsync(
            ApiResponse.Create(context, statusCode, message: ReasonPhrases.GetReasonPhrase(statusCode)));
    }));

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseStaticFiles();
app.UseAuthentication(); // اضافه شده
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false }).AllowAnonymous();
app.MapHealthChecks("/health/ready").AllowAnonymous();


// ۲. قبل از app.Run() این خطوط را اضافه کنید:
app.MapHub<VisitorTracking.Api.Hubs.TrackingHub>("/hubs/tracking",
    options => options.CloseOnAuthenticationExpiration = true).RequireAuthorization();
app.MapHub<VisitorTracking.Api.Hubs.NotificationHub>("/hubs/notifications",
    options => options.CloseOnAuthenticationExpiration = true).RequireAuthorization();


app.Run();

public partial class Program;
