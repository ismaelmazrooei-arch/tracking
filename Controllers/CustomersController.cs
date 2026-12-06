using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using VisitorTracking.Api.Models;
using VisitorTracking.Api.Services;

namespace VisitorTracking.Api.Controllers;

[ApiController]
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
    [Authorize(Policy = Permissions.CustomersView)]
    public async Task<ActionResult<IEnumerable<Customer>>> GetCustomers()
    {
        var customers = await _customerService.GetCustomersAsync();
        return Ok(customers);
    }

    [HttpPost]
    [Authorize(Policy = Permissions.CustomersCreate)]
    public async Task<ActionResult<Customer>> CreateCustomer([FromBody] Customer customer, CancellationToken ct)
    {
        var createdCustomer = await _customerService.CreateCustomerAsync(customer, ct);
        return createdCustomer is null ? Forbid() : Ok(createdCustomer);
    }
}
