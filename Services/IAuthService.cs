using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Services;

public interface IAuthService
{
    Task<User?> RegisterAsync(RegisterDto request);
    Task<User?> RegisterStaffAsync(StaffRegisterDto request, Guid? actor = null);
    Task<string?> LoginAsync(LoginDto request);
    Task<SessionTokens?> LoginSessionAsync(LoginDto request, CancellationToken cancellationToken);
}
