using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Services;

public interface ICustomerService
{
    Task<IEnumerable<Customer>> GetCustomersAsync();
    Task<Customer> CreateCustomerAsync(Customer customer);
}