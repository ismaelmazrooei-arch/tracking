using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Services;

public class AuthService : IAuthService
{
    private readonly AppDbContext _context;
    private readonly IConfiguration _configuration;

    public AuthService(AppDbContext context, IConfiguration configuration)
    {
        _context = context;
        _configuration = configuration;
    }

    public async Task<User?> RegisterAsync(RegisterDto request) => await CreateUserAsync(request, "Visitor");

    public async Task<User?> RegisterStaffAsync(StaffRegisterDto request) => await CreateUserAsync(request, request.Role);

    private async Task<User?> CreateUserAsync(RegisterDto request, string role)
    {
        // بررسی تکراری نبودن نام کاربری
        if (await _context.Users.AnyAsync(u => u.Username == request.Username))
            return null; 

        var user = new User
        {
            Username = request.Username,
            FullName = request.FullName,
            PhoneNumber = request.PhoneNumber,
            Role = role,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password) // هش کردن پسورد
        };

        _context.Users.Add(user);
        await _context.SaveChangesAsync();
        return user;
    }

    public async Task<string?> LoginAsync(LoginDto request)
    {
        var user = await _context.Users.FirstOrDefaultAsync(u => u.Username == request.Username);
        
        // بررسی وجود کاربر و صحت پسورد
        if (user == null || !user.IsActive || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            return null;

        return CreateToken(user);
    }

    private string CreateToken(User user)
    {
        var claims = new List<Claim>
        {
            new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new Claim(ClaimTypes.Name, user.Username),
            new Claim(ClaimTypes.Role, user.Role)
        };

        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_configuration["Jwt:Key"]!));
        var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256Signature);

        var tokenDescriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddDays(1), // اعتبار توکن: ۱ روز
            SigningCredentials = creds,
            Issuer = _configuration["Jwt:Issuer"],
            Audience = _configuration["Jwt:Audience"]
        };

        var tokenHandler = new JwtSecurityTokenHandler();
        var token = tokenHandler.CreateToken(tokenDescriptor);
        
        return tokenHandler.WriteToken(token);
    }
}
