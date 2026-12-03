using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
[Authorize(Roles = "Admin,Supervisor")]
[Route("api/[controller]")]
public class CustomersController : ControllerBase
{
    private readonly ICustomerService _customerService;

    // تزریق وابستگی (Dependency Injection) فقط در سطح سرویس
    public CustomersController(ICustomerService customerService)
    {
        _customerService = customerService;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<Customer>>> GetCustomers()
    {
        var customers = await _customerService.GetCustomersAsync();
        return Ok(customers);
    }

    [HttpPost]
    public async Task<ActionResult<Customer>> CreateCustomer([FromBody] Customer customer)
    {
        var createdCustomer = await _customerService.CreateCustomerAsync(customer);
        return Ok(createdCustomer);
    }
}
