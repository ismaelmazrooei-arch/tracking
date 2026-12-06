using Microsoft.EntityFrameworkCore.Storage;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public interface ICustomerRepository
{
    FieldScope Scope { get; }
    Task<IEnumerable<Customer>> GetAllAsync();
    Task<Customer> AddAsync(Customer customer);
    Task<SecurityPage<CustomerSummary>> ListAsync(CustomerSearch search, CancellationToken ct);
    Task<CustomerDetail?> ReadAsync(Guid id, CancellationToken ct);
    Task<List<CustomerDetail>> ExportAsync(CustomerSearch search, int limit, CancellationToken ct);
    Task<List<CustomerMarker>> MapAsync(double west, double south, double east, double north, CancellationToken ct);
    Task<IDbContextTransaction> BeginLocationWriteAsync(CancellationToken ct);
    Task<Guid?> FindZoneAsync(double longitude, double latitude, CancellationToken ct);
    Task<bool> IsZoneVisibleAsync(Guid? id, CancellationToken ct);
    Task<bool> IsVisitorEligibleAsync(Guid id, Guid? zoneId, CancellationToken ct);
    Task<Customer?> FindAsync(Guid id, CancellationToken ct);
    Task<bool> CategoryExistsAsync(Guid id, CancellationToken ct);
    Task<List<CategorySummary>> ListCategoriesAsync(CancellationToken ct);
    Task<List<CustomerZoneOption>> ListZonesAsync(CancellationToken ct);
    Task<CustomerCategory?> FindCategoryAsync(Guid id, CancellationToken ct);
    void Add(Customer customer);
    void AddCategory(CustomerCategory category);
    void AddAudit(SecurityAudit audit);
    Task SaveAsync(CancellationToken ct);
}
