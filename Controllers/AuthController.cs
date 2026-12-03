using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    [HttpPost("register")]
    public async Task<IActionResult> Register([FromBody] RegisterDto request)
    {
        var user = await _authService.RegisterAsync(request);
        if (user == null) return Conflict(new { message = "Username is already in use." });
        return Ok(new { Message = "ثبت‌نام با موفقیت انجام شد." });
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginDto request)
    {
        var token = await _authService.LoginAsync(request);
        if (token == null) return Unauthorized("نام کاربری یا رمز عبور اشتباه است.");
        return Ok(new { Token = token });
    }

    [Authorize(Roles = "Admin")]
    [HttpPost("staff")]
    public async Task<IActionResult> RegisterStaff([FromBody] StaffRegisterDto request)
    {
        var user = await _authService.RegisterStaffAsync(request);
        if (user == null) return Conflict(new { message = "Username is already in use." });
        return Created(string.Empty, new { user.Id, user.Username, user.Role });
    }
}
