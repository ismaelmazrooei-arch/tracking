using Microsoft.EntityFrameworkCore;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.Repositories;
using VisitorTracking.Api.Services;

var builder = WebApplication.CreateBuilder(args);

// ۱. تنظیم اتصال به دیتابیس PostgreSQL با پشتیبانی از PostGIS
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(
        builder.Configuration.GetConnectionString("Postgres"),
        x => x.UseNetTopologySuite() 
    ));

// ۲. اضافه کردن سرویس‌های کنترلر
builder.Services.AddControllers();
// ثبت لایه‌های ریپازیتوری و سرویس (Dependency Injection)
builder.Services.AddScoped<ICustomerRepository, CustomerRepository>();
builder.Services.AddScoped<ICustomerService, CustomerService>();

// ۳. تنظیمات Swagger (با استفاده از Swashbuckle)
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

var app = builder.Build();

// ۴. فعال‌سازی Swagger در محیط توسعه
if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthorization();
app.MapControllers();

app.Run();