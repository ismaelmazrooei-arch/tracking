using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Authorization;
using VisitorTracking.Api.Hubs;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Services;
using Xunit;

namespace VisitorTracking.Api.Tests;

public sealed class AuthenticationSecurityTests
{
    private static WebApplicationFactory<Program> CreateApp()
    {
        var databaseName = Guid.NewGuid().ToString();
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:Key", "test-only-signing-key-at-least-32-bytes-long");
            builder.UseSetting("Jwt:Issuer", "VisitorTrackingTests");
            builder.UseSetting("Jwt:Audience", "VisitorTrackingTests");
            builder.UseSetting("ConnectionStrings:Postgres", "Host=localhost;Database=tests");
            builder.UseSetting("ConnectionStrings:Valkey", "localhost:6379");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(databaseName));
            });
        });
    }

    [Fact]
    public async Task PublicRegistration_AlwaysCreatesVisitor_EvenWhenRoleIsPosted()
    {
        using var app = CreateApp();
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            username = "public-user",
            password = "a-strong-test-password",
            fullName = "Public User",
            phoneNumber = "+12025550123",
            role = "Admin"
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var scope = app.Services.CreateScope();
        var user = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
            .Users.SingleAsync(user => user.Username == "public-user");
        Assert.Equal("Visitor", user.Role);
    }

    [Fact]
    public async Task Login_RejectsInactiveUser_AndAcceptsActiveUser()
    {
        using var app = CreateApp();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Users.AddRange(
            MakeUser("inactive", false),
            MakeUser("active", true));
        await db.SaveChangesAsync();
        using var client = app.CreateClient();

        var inactive = await client.PostAsJsonAsync("/api/auth/login", new
            { username = "inactive", password = "correct-password" });
        var active = await client.PostAsJsonAsync("/api/auth/login", new
            { username = "active", password = "correct-password" });

        Assert.Equal(HttpStatusCode.Unauthorized, inactive.StatusCode);
        Assert.Equal(HttpStatusCode.OK, active.StatusCode);
    }

    [Fact]
    public async Task StaffRegistration_RequiresAuthorizedAdmin()
    {
        using var app = CreateApp();
        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/staff", new
        {
            username = "new-admin", password = "a-strong-test-password",
            fullName = "New Admin", phoneNumber = "+12025550123", role = "Admin"
        });

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task BootstrapAdminSecrets_CreateFirstAdminOnly()
    {
        using var app = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Jwt:Key", "test-only-signing-key-at-least-32-bytes-long");
            builder.UseSetting("Jwt:Issuer", "VisitorTrackingTests");
            builder.UseSetting("Jwt:Audience", "VisitorTrackingTests");
            builder.UseSetting("ConnectionStrings:Postgres", "Host=localhost;Database=tests");
            builder.UseSetting("ConnectionStrings:Valkey", "localhost:6379");
            builder.UseSetting("BootstrapAdmin:Username", "first-admin");
            builder.UseSetting("BootstrapAdmin:Password", "a-strong-bootstrap-password");
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<AppDbContext>();
                services.RemoveAll<DbContextOptions<AppDbContext>>();
                services.RemoveAll<Microsoft.EntityFrameworkCore.Infrastructure.IDbContextOptionsConfiguration<AppDbContext>>();
                services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase("bootstrap-admin-test"));
            });
        });

        using var client = app.CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/login", new
            { username = "first-admin", password = "a-strong-bootstrap-password" });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CustomersAndTrackingHub_RejectAnonymousRequests()
    {
        using var app = CreateApp();
        using var client = app.CreateClient();

        var customers = await client.GetAsync("/api/customers");
        var hub = await client.PostAsync("/hubs/tracking/negotiate?negotiateVersion=1", null);

        Assert.Equal(HttpStatusCode.Unauthorized, customers.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, hub.StatusCode);
    }

    [Fact]
    public async Task VersionedLogin_WrapsTokenAndPreservesLegacyResponse()
    {
        using var app = CreateApp();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Users.Add(MakeUser("versioned-login", true));
        await db.SaveChangesAsync();
        using var client = app.CreateClient();
        var credentials = new { username = "versioned-login", password = "correct-password" };

        using var versioned = await client.PostAsJsonAsync("/api/v1/auth/login", credentials);
        Assert.Equal(HttpStatusCode.OK, versioned.StatusCode);
        var envelope = await versioned.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(envelope.GetProperty("success").GetBoolean());
        Assert.False(string.IsNullOrWhiteSpace(envelope.GetProperty("data").GetProperty("token").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(envelope.GetProperty("traceId").GetString()));

        using var legacy = await client.PostAsJsonAsync("/api/auth/login", credentials);
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        var body = await legacy.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("token").GetString()));
        Assert.False(body.TryGetProperty("success", out _));
    }

    [Theory]
    [InlineData("/api/v1/auth/login", HttpStatusCode.BadRequest)]
    [InlineData("/api/v1/auth/staff", HttpStatusCode.Unauthorized)]
    [InlineData("/api/v1/unknown", HttpStatusCode.NotFound)]
    public async Task VersionedErrors_ReturnEnvelopeWithOriginalStatus(string path, HttpStatusCode status)
    {
        using var app = CreateApp();
        using var client = app.CreateClient();

        using var response = await client.PostAsJsonAsync(path, new { });

        Assert.Equal(status, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("data").ValueKind);
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("message").GetString()));
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
        if (status == HttpStatusCode.BadRequest)
            Assert.NotEmpty(body.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task VersionedUnexpectedError_ReturnsGenericMessage()
    {
        using var app = CreateApp();
        using var appWithFailingAuth = app.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddScoped<IAuthService>(_ => new FailingAuthService())));
        using var client = appWithFailingAuth.CreateClient();

        using var response = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { username = "failing-login", password = "test-password" });

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
        Assert.Equal("An unexpected error occurred.", body.GetProperty("message").GetString());
        Assert.False(string.IsNullOrWhiteSpace(body.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task Swagger_DeclaresBearerSchemeOnProtectedOperations()
    {
        using var app = CreateApp();
        using var client = app.CreateClient();

        var document = await client.GetFromJsonAsync<JsonElement>("/swagger/v1/swagger.json");
        var paths = document.GetProperty("paths");
        var login = paths.GetProperty("/api/v1/auth/login").GetProperty("post");
        var staff = paths.GetProperty("/api/v1/auth/staff").GetProperty("post");

        Assert.False(login.TryGetProperty("security", out _));
        Assert.True(staff.GetProperty("security")[0].TryGetProperty("Bearer", out _));
    }

    [Fact]
    public async Task RefreshReuse_RevokesRotatedTokenAndItsAccessSession()
    {
        using var app = CreateApp();
        await SeedAsync(app, MakeUser("session-user", true));
        using var client = app.CreateClient();
        var first = await SignInAsync(client, "session-user");

        using var rotated = await client.PostAsJsonAsync("/api/v1/auth/refresh", new { first.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, rotated.StatusCode);
        var second = await ReadTokensAsync(rotated);
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", second.Token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { first.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { second.RefreshToken })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task BrowserSession_SetsHttpOnlyCookieAndLogoutRevokesSession()
    {
        using var app = CreateApp();
        await SeedAsync(app, MakeUser("browser-user", true));
        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Add("X-Session-Mode", "cookie");
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { username = "browser-user", password = "correct-password" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var cookie = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        var body = await login.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("data").TryGetProperty("refreshToken", out _));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            body.GetProperty("data").GetProperty("token").GetString());

        using var missingHeader = app.CreateClient();
        missingHeader.DefaultRequestHeaders.Add("Cookie", cookie.Split(';')[0]);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await missingHeader.PostAsJsonAsync("/api/v1/auth/refresh", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,
            (await client.PostAsJsonAsync("/api/v1/auth/logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
    }

    [Fact]
    public async Task FailedLogins_LockAccountAcrossLegacyAndVersionedRoutes()
    {
        using var app = CreateApp();
        await SeedAsync(app, MakeUser("locked-user", true));
        using var client = app.CreateClient();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var rejected = await client.PostAsJsonAsync("/api/auth/login",
                new { username = "locked-user", password = "incorrect-password" });
            Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        }

        using var locked = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { username = "locked-user", password = "correct-password" });
        Assert.Equal(HttpStatusCode.Unauthorized, locked.StatusCode);
        using var scope = app.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.True(await database.SecurityAudits.AnyAsync(entry => entry.Action == "account.locked"));
    }

    [Fact]
    public async Task LoginRateLimit_AppliesAcrossLegacyAndVersionedRoutes()
    {
        using var app = CreateApp();
        using var client = app.CreateClient();
        for (var attempt = 0; attempt < 30; attempt++)
        {
            using var invalid = await client.PostAsJsonAsync("/api/auth/login", new { });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        }

        using var limited = await client.PostAsJsonAsync("/api/v1/auth/login", new { });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var body = await limited.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(body.GetProperty("success").GetBoolean());
    }

    [Fact]
    public async Task PasswordChange_InvalidatesLegacyAndVersionedTokens()
    {
        using var app = CreateApp();
        await SeedAsync(app, MakeUser("change-user", true));
        using var client = app.CreateClient();
        var session = await SignInAsync(client, "change-user");
        using var legacy = await client.PostAsJsonAsync("/api/auth/login",
            new { username = "change-user", password = "correct-password" });
        var legacyBody = await legacy.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", session.Token);
        using var change = await client.PostAsJsonAsync("/api/v1/auth/change-password",
            new { currentPassword = "correct-password", newPassword = "replacement-password" });
        Assert.Equal(HttpStatusCode.NoContent, change.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.PostAsJsonAsync("/api/v1/auth/refresh", new { session.RefreshToken })).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", legacyBody.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        await SignInAsync(client, "change-user", "replacement-password");
    }

    [Fact]
    public async Task ManagedPermission_ChangesApiAccessWithoutReissuingToken()
    {
        using var app = CreateApp();
        var administrator = MakeUser("permission-admin", true);
        administrator.Role = "Admin";
        var viewer = MakeUser("permission-viewer", true);
        viewer.Role = "Viewer";
        await SeedAsync(app, administrator, viewer);
        using var adminClient = app.CreateClient();
        using var viewerClient = app.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await SignInAsync(adminClient, administrator.Username)).Token);
        viewerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await SignInAsync(viewerClient, viewer.Username)).Token);

        Assert.Equal(HttpStatusCode.OK, (await viewerClient.GetAsync("/api/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/v1/users")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await adminClient.PutAsJsonAsync(
            "/api/v1/roles/Viewer/permissions/Users.Manage", new { allowed = true })).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await adminClient.PutAsJsonAsync(
            "/api/v1/roles/Viewer/permissions/Customers.View", new { allowed = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/customers")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await adminClient.GetAsync("/api/v1/users")).StatusCode);
    }

    [Fact]
    public async Task AdministratorChangesAndResetsAccount_RevokesItsExistingSession()
    {
        using var app = CreateApp();
        var administrator = MakeUser("account-admin", true);
        administrator.Role = "Admin";
        var staff = MakeUser("managed-account", true);
        await SeedAsync(app, administrator, staff);
        using var adminClient = app.CreateClient();
        using var staffClient = app.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await SignInAsync(adminClient, administrator.Username)).Token);
        staffClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await SignInAsync(staffClient, staff.Username)).Token);

        using var update = await adminClient.PutAsJsonAsync($"/api/v1/users/{staff.Id}", new { role = "Viewer", isActive = true });
        Assert.Equal(HttpStatusCode.NoContent, update.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await staffClient.GetAsync("/api/v1/auth/me")).StatusCode);
        using var reset = await adminClient.PostAsJsonAsync($"/api/v1/users/{staff.Id}/reset-password",
            new { newPassword = "replacement-password" });
        Assert.Equal(HttpStatusCode.NoContent, reset.StatusCode);
        await SignInAsync(staffClient, staff.Username, "replacement-password");

        using var audit = await adminClient.GetAsync("/api/v1/audit-logs");
        Assert.Equal(HttpStatusCode.OK, audit.StatusCode);
        var body = await audit.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Contains(body.GetProperty("data").GetProperty("items").EnumerateArray(),
            entry => entry.GetProperty("action").GetString() == "password.reset" &&
                     entry.GetProperty("actorId").GetGuid() == administrator.Id);
    }

    [Fact]
    public void TrackingHub_AllowsVisitorsToSendAndOnlyManagersToReadLocations()
    {
        var sendLocation = typeof(TrackingHub).GetMethod(nameof(TrackingHub.SendLocation))!;
        var getLocations = typeof(TrackingHub).GetMethod(nameof(TrackingHub.GetTrackedLocations))!;

        Assert.Equal(Permissions.TrackingSubmit, sendLocation.GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>().Single().Policy);
        Assert.Equal(Permissions.TrackingView, getLocations.GetCustomAttributes(typeof(AuthorizeAttribute), true)
            .Cast<AuthorizeAttribute>().Single().Policy);
    }

    [Fact]
    public async Task CustomerLists_PreserveLegacyShapeAndRequireAuthenticationForVersionedRoutes()
    {
        using var app = CreateApp();
        using var client = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/customers")).StatusCode);
        var administrator = MakeUser("customer-admin", true);
        administrator.Role = "Admin";
        await SeedAsync(app, administrator);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await SignInAsync(client, administrator.Username)).Token);

        using var legacy = await client.GetAsync("/api/customers");
        using var versioned = await client.GetAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        Assert.Equal(HttpStatusCode.OK, versioned.StatusCode);
        Assert.Equal(JsonValueKind.Array, (await legacy.Content.ReadFromJsonAsync<JsonElement>()).ValueKind);
        var body = await versioned.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(JsonValueKind.Array, body.GetProperty("data").GetProperty("items").ValueKind);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await client.GetAsync("/api/v1/customers?search=sample&page=0")).StatusCode);
    }

    [Fact]
    public async Task CustomerWrites_RejectMissingAndOutOfRangeCoordinates()
    {
        using var app = CreateApp();
        using var client = app.CreateClient();
        var administrator = MakeUser("customer-validation-admin", true);
        administrator.Role = "Admin";
        await SeedAsync(app, administrator);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await SignInAsync(client, administrator.Username)).Token);
        using var missing = await client.PostAsJsonAsync("/api/v1/customers",
            new { customerCode = "NO-POINT", firstName = "Customer", isActive = true });
        using var invalid = await client.PostAsJsonAsync("/api/v1/customers",
            new { customerCode = "INVALID", firstName = "Customer", latitude = 35, longitude = 181, isActive = true });
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
    }

    [Fact]
    public async Task SupervisorCustomerLists_ExcludeOtherTeamsEvenInASharedZone()
    {
        using var app = CreateApp();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var supervisor = MakeUser("scoped-supervisor", true);
        supervisor.Role = "Supervisor";
        var otherSupervisor = MakeUser("other-team-supervisor", true);
        otherSupervisor.Role = "Supervisor";
        var ownTeam = new Team { Code = "OWN", Name = "Own", SupervisorId = supervisor.Id };
        var otherTeam = new Team { Code = "OTHER", Name = "Other", SupervisorId = otherSupervisor.Id };
        var ownVisitor = MakeUser("own-team-visitor", true);
        ownVisitor.TeamId = ownTeam.Id;
        var otherVisitor = MakeUser("other-team-visitor", true);
        otherVisitor.TeamId = otherTeam.Id;
        var zone = new Zone { Name = "Shared", Code = "SHARED" };
        var ownCustomer = new Customer { Name = "Own customer", ZoneId = zone.Id, AssignedVisitorId = ownVisitor.Id, CustomerCode = "OWN" };
        var otherCustomer = new Customer { Name = "Other customer", ZoneId = zone.Id, AssignedVisitorId = otherVisitor.Id, CustomerCode = "OTHER" };
        db.AddRange(supervisor, otherSupervisor, ownTeam, otherTeam, ownVisitor, otherVisitor, zone, ownCustomer, otherCustomer,
            new TeamZoneAssignment { TeamId = ownTeam.Id, ZoneId = zone.Id },
            new TeamZoneAssignment { TeamId = otherTeam.Id, ZoneId = zone.Id });
        await db.SaveChangesAsync();

        using var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            (await SignInAsync(client, supervisor.Username)).Token);
        using var legacy = await client.GetAsync("/api/customers");
        using var versioned = await client.GetAsync("/api/v1/customers");
        Assert.Equal(HttpStatusCode.OK, legacy.StatusCode);
        Assert.Equal(HttpStatusCode.OK, versioned.StatusCode);
        Assert.Equal("Own customer", Assert.Single((await legacy.Content.ReadFromJsonAsync<JsonElement>())
            .EnumerateArray()).GetProperty("name").GetString());
        var result = (await versioned.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
        Assert.Equal(1, result.GetProperty("totalCount").GetInt32());
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/v1/customers/{otherCustomer.Id}")).StatusCode);
    }

    private static User MakeUser(string username, bool active) => new()
    {
        Username = username,
        FullName = username,
        PhoneNumber = "+12025550123",
        Role = "Visitor",
        IsActive = active,
        PasswordHash = BCrypt.Net.BCrypt.HashPassword("correct-password")
    };

    private static async Task SeedAsync(WebApplicationFactory<Program> app, params User[] users)
    {
        using var scope = app.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        database.Users.AddRange(users);
        await database.SaveChangesAsync();
    }

    private static async Task<SessionTokens> SignInAsync(HttpClient client, string username, string password = "correct-password")
    {
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { username, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadTokensAsync(response);
    }

    private static async Task<SessionTokens> ReadTokensAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        return body.GetProperty("data").Deserialize<SessionTokens>(new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
    }

    private sealed class FailingAuthService : IAuthService
    {
        public Task<User?> RegisterAsync(RegisterDto request) => throw new NotSupportedException();

        public Task<User?> RegisterStaffAsync(StaffRegisterDto request, Guid? actor = null) => throw new NotSupportedException();

        public Task<string?> LoginAsync(LoginDto request) => throw new InvalidOperationException("Internal auth error.");

        public Task<SessionTokens?> LoginSessionAsync(LoginDto request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Internal auth error.");
    }
}
