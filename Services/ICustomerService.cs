using VisitorTracking.Api.Models;
using VisitorTracking.Api.DTOs;

namespace VisitorTracking.Api.Services;

public interface ICustomerService
{
    Task<IEnumerable<Customer>> GetCustomersAsync();
    Task<Customer?> CreateCustomerAsync(Customer customer, CancellationToken ct = default);
    Task<SecurityPage<CustomerSummary>> ListAsync(CustomerSearch search, CancellationToken ct);
    Task<CustomerDetail?> DetailsAsync(Guid id, CancellationToken ct);
    Task<List<CustomerMarker>> MapAsync(double west, double south, double east, double north, CancellationToken ct);
    Task<CustomerResult> SaveAsync(CustomerInput input, Guid? id, Guid actor, CancellationToken ct);
    Task<CustomerResult> DeleteAsync(Guid id, Guid actor, CancellationToken ct);
    Task<CustomerResult> ImportAsync(Stream stream, Guid actor, CancellationToken ct);
    Task<byte[]?> ExportAsync(CustomerSearch search, CancellationToken ct);
    Task<List<CategorySummary>> ListCategoriesAsync(CancellationToken ct);
    Task<List<CustomerZoneOption>> ListZonesAsync(CancellationToken ct);
    Task<CustomerResult> SaveCategoryAsync(CategoryInput input, Guid? id, Guid actor, CancellationToken ct);
}
