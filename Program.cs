using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.Repositories;
using VisitorTracking.Api.Services;
using StackExchange.Redis;

var builder = WebApplication.CreateBuilder(args);

// DbContext
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("Postgres"),
        x => x.UseNetTopologySuite()
    ));
// ثبت سرویس‌ها
builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<IAuthService, AuthService>();

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(); // Swagger ساده
builder.Services.AddSignalR();


// تنظیمات CORS برای اجازه دادن به فرانت‌اند (Angular)
// تنظیمات CORS
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy.WithOrigins(
                "http://localhost:4200", // آدرس Angular
                "http://localhost:5026"  // آدرس خود سرور برای تست
              )
              .AllowAnyHeader()
              .AllowAnyMethod()
              .AllowCredentials(); // این خط برای SignalR ضروری است
    });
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
            IssuerSigningKey = new Microsoft.IdentityModel.Tokens.SymmetricSecurityKey(
                System.Text.Encoding.UTF8.GetBytes(builder.Configuration["Jwt:Key"]!))
        };
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                var token = context.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && context.HttpContext.Request.Path.StartsWithSegments("/hubs/tracking"))
                    context.Token = token;
                return Task.CompletedTask;
            }
        };
    });

var app = builder.Build();

app.UseCors("AllowAll");

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseStaticFiles();
app.UseAuthentication(); // اضافه شده
app.UseAuthorization();
app.MapControllers();


// ۲. قبل از app.Run() این خطوط را اضافه کنید:
app.MapHub<VisitorTracking.Api.Hubs.TrackingHub>("/hubs/tracking").RequireAuthorization();


app.Run();
