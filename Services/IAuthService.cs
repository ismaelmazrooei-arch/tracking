using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Services;

public interface IAuthService
{
    Task<User?> RegisterAsync(RegisterDto request);
    Task<User?> RegisterStaffAsync(StaffRegisterDto request);
    Task<string?> LoginAsync(LoginDto request);
}
