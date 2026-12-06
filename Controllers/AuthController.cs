using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.RateLimiting;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Infrastructure;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[Route(ApiResponse.RoutePrefix + "/auth")]
public class AuthController(
    IAuthService authService, SessionService sessions, SecurityAdministrationService security,
    IWebHostEnvironment environment) : ControllerBase
{
    private const string RefreshCookie = "visitor_refresh";
    private const string CookiePath = "/api/v1/auth";
    private bool UseCookie => Request.Headers["X-Session-Mode"] == "cookie";

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterDto request)
    {
        var user = await authService.RegisterAsync(request);
        if (user == null) return Conflict(new ProblemDetails
        {
            Title = "Username is already in use.",
            Status = StatusCodes.Status409Conflict
        });
        return Ok(new { Message = "ثبت‌نام با موفقیت انجام شد." });
    }

    [HttpPost("login")]
    [EnableRateLimiting("authentication")]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> Login([FromBody] LoginDto request, CancellationToken cancellationToken)
    {
        if (ApiResponse.IsVersioned(Request))
        {
            var tokens = await authService.LoginSessionAsync(request, cancellationToken);
            return tokens is null ? LoginRejected() : SessionResponse(tokens);
        }

        var token = await authService.LoginAsync(request);
        return token is null ? LoginRejected() : Ok(new { Token = token });
    }

    [Authorize(Policy = Permissions.UsersManage)]
    [HttpPost("staff")]
    public async Task<IActionResult> RegisterStaff([FromBody] StaffRegisterDto request)
    {
        var user = await authService.RegisterStaffAsync(request, SecurityAdministrationService.Subject(User));
        if (user == null) return Conflict(new ProblemDetails
        {
            Title = "Username is already in use.",
            Status = StatusCodes.Status409Conflict
        });
        return Created(string.Empty, new { user.Id, user.Username, user.Role });
    }

    [HttpPost("~" + CookiePath + "/refresh")]
    [EnableRateLimiting("authentication")]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> Refresh(RefreshRequest request, CancellationToken cancellationToken)
    {
        var rawToken = ReadRefreshToken(request);
        var tokens = rawToken is null ? null : await sessions.ExchangeAsync(rawToken, false, cancellationToken);
        return tokens is null ? Unauthorized() : SessionResponse(tokens);
    }

    [HttpPost("~" + CookiePath + "/logout")]
    [HttpPost("~" + CookiePath + "/revoke")]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> Logout(RefreshRequest request, CancellationToken cancellationToken)
    {
        var rawToken = ReadRefreshToken(request);
        if (rawToken is not null)
            await sessions.ExchangeAsync(rawToken, true, cancellationToken);
        if (UseCookie)
            Response.Cookies.Delete(RefreshCookie, BrowserCookie());
        return NoContent();
    }

    [Authorize]
    [HttpGet("~" + CookiePath + "/me")]
    [ResponseCache(NoStore = true)]
    public async Task<IActionResult> Me(CancellationToken cancellationToken)
    {
        var current = await security.GetCurrentAsync(SecurityAdministrationService.Subject(User), cancellationToken);
        return current is null ? Unauthorized() : Ok(current);
    }

    [Authorize]
    [HttpPost("~" + CookiePath + "/change-password")]
    [EnableRateLimiting("authentication")]
    public async Task<IActionResult> ChangePassword(ChangePasswordRequest request, CancellationToken cancellationToken)
    {
        var id = SecurityAdministrationService.Subject(User);
        var result = await security.SetPasswordAsync(id, id, request.NewPassword, request.CurrentPassword, cancellationToken);
        return result switch
        {
            AccountResult.Success => NoContent(),
            AccountResult.Conflict => Conflict(),
            _ => BadRequest(new ProblemDetails { Title = "Password change was rejected." })
        };
    }

    private string? ReadRefreshToken(RefreshRequest request) =>
        UseCookie ? Request.Cookies[RefreshCookie] : request.RefreshToken;

    private IActionResult SessionResponse(SessionTokens tokens)
    {
        if (!UseCookie)
            return Ok(tokens);

        var cookie = BrowserCookie();
        cookie.Expires = tokens.RefreshExpiresAt;
        Response.Cookies.Append(RefreshCookie, tokens.RefreshToken, cookie);
        return Ok(new { tokens.Token, tokens.ExpiresAt, tokens.RefreshExpiresAt });
    }

    private CookieOptions BrowserCookie() => new()
    {
        Path = CookiePath, HttpOnly = true, Secure = Request.IsHttps || !environment.IsDevelopment(),
        SameSite = SameSiteMode.Strict, IsEssential = true
    };

    private IActionResult LoginRejected() => Unauthorized(new ProblemDetails
    {
        Title = "Invalid username or password.",
        Status = StatusCodes.Status401Unauthorized
    });
}
