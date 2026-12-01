using VisitorTracking.Api.Models;
using VisitorTracking.Api.Repositories;

namespace VisitorTracking.Api.Services;

public class CustomerService : ICustomerService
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

    public async Task<Customer> CreateCustomerAsync(Customer customer)
    {
        // منطق برنامه: تنظیم SRID برای مختصات جغرافیایی
        if (customer.Location != null)
        {
            customer.Location.SRID = 4326;
        }
        
        return await _repository.AddAsync(customer);
    }
}