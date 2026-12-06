using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public partial class CustomerService : ICustomerService
{
    private readonly ICustomerRepository _repository;

    public CustomerService(ICustomerRepository repository)
    {
        _repository = repository;
    }

    public async Task<IEnumerable<Customer>> GetCustomersAsync()
    {
        return await _repository.GetAllAsync();
    }

    public async Task<Customer?> CreateCustomerAsync(Customer customer, CancellationToken ct = default)
    {
        customer.CustomerCode = $"LEGACY-{customer.Id:D}".ToUpperInvariant();
        customer.Zone = null;
        // منطق برنامه: تنظیم SRID برای مختصات جغرافیایی
        if (customer.Location != null)
        {
            customer.Location.SRID = Wgs84.Srid;
        }
        var scope = _repository.Scope;
        if (scope.IsRestricted)
        {
            if (scope.Role == "Visitor" || customer.Location is not { IsEmpty: false } point)
                return null;

            await using var tx = await _repository.BeginLocationWriteAsync(ct);
            var zoneId = await _repository.FindZoneAsync(point.X, point.Y, ct);
            if (!await _repository.IsZoneVisibleAsync(zoneId, ct))
                return null;

            customer.ZoneId = zoneId;
            customer.CreatedById = scope.ActorId;
            _repository.Add(customer);
            Audit(scope.ActorId, customer.Id, "customer.created", customer.CustomerCode);
            await _repository.SaveAsync(ct);
            await tx.CommitAsync(ct);
            return customer;
        }

        return await _repository.AddAsync(customer);
    }
}
