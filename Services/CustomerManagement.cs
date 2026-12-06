using System.ComponentModel.DataAnnotations;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Services;

public partial class CustomerService
{
    public Task<SecurityPage<CustomerSummary>> ListAsync(CustomerSearch search, CancellationToken ct) =>
        _repository.ListAsync(search, ct);

    public Task<CustomerDetail?> DetailsAsync(Guid id, CancellationToken ct) => _repository.ReadAsync(id, ct);

    public Task<List<CustomerMarker>> MapAsync(double west, double south, double east, double north, CancellationToken ct) =>
        _repository.MapAsync(west, south, east, north, ct);

    public Task<List<CategorySummary>> ListCategoriesAsync(CancellationToken ct) => _repository.ListCategoriesAsync(ct);
    public Task<List<CustomerZoneOption>> ListZonesAsync(CancellationToken ct) => _repository.ListZonesAsync(ct);

    public async Task<CustomerResult> SaveAsync(CustomerInput input, Guid? id, Guid actor, CancellationToken ct)
    {
        if (Validate(input) is { } error)
            return Invalid(error);
        if (!id.HasValue && _repository.Scope.Role == "Visitor")
            return Forbidden();

        await using var transaction = await _repository.BeginLocationWriteAsync(ct);
        var customer = id.HasValue ? await _repository.FindAsync(id.Value, ct) : new Customer { CreatedById = actor };
        if (customer is null)
            return Missing();
        if (input.CategoryId is { } category && !await _repository.CategoryExistsAsync(category, ct))
            return Invalid("The customer category does not exist.");

        await ApplyAsync(customer, input, ct);
        if (!await _repository.IsZoneVisibleAsync(customer.ZoneId, ct))
            return Forbidden();
        if (customer.AssignedVisitorId is { } visitorId && (!customer.IsActive ||
            !await _repository.IsVisitorEligibleAsync(visitorId, customer.ZoneId, ct)))
        {
            // A scoped visitor cannot move their customer beyond their own assignment.
            if (_repository.Scope.Role == "Visitor") return Forbidden();
            customer.AssignedVisitorId = null;
        }
        if (!id.HasValue)
            _repository.Add(customer);
        Audit(actor, customer.Id, id.HasValue ? "customer.updated" : "customer.created", customer.CustomerCode);

        if (await PersistAsync(ct) is { } conflict)
            return conflict;

        var detail = await _repository.ReadAsync(customer.Id, ct);
        await transaction.CommitAsync(ct);
        return new(CustomerStatus.Success, Customer: detail);
    }

    public async Task<CustomerResult> DeleteAsync(Guid id, Guid actor, CancellationToken ct)
    {
        var customer = await _repository.FindAsync(id, ct);
        if (customer is null)
            return Missing();

        customer.DeletedAt = DateTime.UtcNow;
        customer.IsActive = false;
        customer.ZoneId = null;
        customer.AssignedVisitorId = null;
        Audit(actor, customer.Id, "customer.deleted", customer.CustomerCode);
        return await PersistAsync(ct) ?? new(CustomerStatus.Success);
    }

    public async Task<CustomerResult> SaveCategoryAsync(CategoryInput input, Guid? id, Guid actor, CancellationToken ct)
    {
        if (_repository.Scope.IsRestricted) return Forbidden();
        var name = input.Name.Trim();
        if (name.Length is 0 or > 100)
            return Invalid("A category name is required.");
        var category = id.HasValue ? await _repository.FindCategoryAsync(id.Value, ct) : new CustomerCategory();
        if (category is null)
            return Missing();
        category.Name = name;
        category.NameKey = name.ToUpperInvariant();
        if (!id.HasValue)
            _repository.AddCategory(category);
        Audit(actor, category.Id, id.HasValue ? "customer_category.updated" : "customer_category.created", name);
        return await PersistAsync(ct) ?? new(CustomerStatus.Success, Category: new(category.Id, category.Name));
    }

    public async Task<CustomerResult> ImportAsync(Stream stream, Guid actor, CancellationToken ct)
    {
        if (_repository.Scope.Role == "Visitor") return Forbidden();
        var rows = CustomerCsv.Read(stream, ct);
        if (rows.Error is { } error)
            return Invalid(error);

        var codes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var row in rows.Rows)
        {
            if (Validate(row.Input) is { } invalid)
                return Invalid($"CSV row {row.Number}. {invalid}");
            if (!codes.Add(row.Input.CustomerCode))
                return new(CustomerStatus.Conflict, $"CSV row {row.Number}. Duplicate customer code.");
        }

        await using var transaction = await _repository.BeginLocationWriteAsync(ct);
        foreach (var category in rows.Rows.Select(row => row.Input.CategoryId).OfType<Guid>().Distinct())
        {
            if (!await _repository.CategoryExistsAsync(category, ct))
                return Invalid("A CSV customer category does not exist.");
        }

        foreach (var row in rows.Rows)
        {
            var customer = new Customer { CreatedById = actor };
            await ApplyAsync(customer, row.Input, ct);
            if (!await _repository.IsZoneVisibleAsync(customer.ZoneId, ct))
                return new(CustomerStatus.Forbidden, $"CSV row {row.Number}. The customer is outside your zone scope.");
            _repository.Add(customer);
            Audit(actor, customer.Id, "customer.imported", customer.CustomerCode);
        }

        if (await PersistAsync(ct) is { } conflict)
            return conflict;
        await transaction.CommitAsync(ct);
        return new(CustomerStatus.Success, Imported: rows.Rows.Count);
    }

    public async Task<byte[]?> ExportAsync(CustomerSearch search, CancellationToken ct)
    {
        const int maxRows = 10_000;
        var rows = await _repository.ExportAsync(search, maxRows + 1, ct);
        return rows.Count > maxRows ? null : CustomerCsv.Write(rows);
    }

    private async Task ApplyAsync(Customer customer, CustomerInput input, CancellationToken ct)
    {
        customer.CustomerCode = input.CustomerCode.ToUpperInvariant();
        customer.FirstName = input.FirstName?.Trim() ?? "";
        customer.LastName = input.LastName?.Trim() ?? "";
        customer.BusinessName = input.BusinessName?.Trim() ?? "";
        customer.Name = customer.BusinessName.Length > 0
            ? customer.BusinessName : $"{customer.FirstName} {customer.LastName}".Trim();
        customer.Mobile = input.Mobile?.Trim() ?? "";
        customer.Phone = input.Phone?.Trim() ?? "";
        customer.Address = input.Address?.Trim() ?? "";
        customer.PostalCode = input.PostalCode?.Trim() ?? "";
        customer.Description = input.Description?.Trim() ?? "";
        customer.CategoryId = input.CategoryId;
        customer.IsActive = input.IsActive!.Value;
        var longitude = input.Longitude!.Value;
        var latitude = input.Latitude!.Value;
        customer.Location = Wgs84.CreatePoint(longitude, latitude);
        customer.ZoneId = await _repository.FindZoneAsync(longitude, latitude, ct);
    }

    private static string? Validate(CustomerInput input)
    {
        var validation = new List<ValidationResult>();
        if (!Validator.TryValidateObject(input, new ValidationContext(input), validation, true))
            return validation[0].ErrorMessage ?? "Invalid customer details.";
        if (string.IsNullOrWhiteSpace(input.BusinessName) && string.IsNullOrWhiteSpace(input.FirstName) &&
            string.IsNullOrWhiteSpace(input.LastName))
            return "A business or contact name is required.";
        if (input.Longitude is not { } longitude || input.Latitude is not { } latitude ||
            !Wgs84.IsValidPosition(longitude, latitude))
            return "Valid WGS84 coordinates are required.";
        return null;
    }

    private void Audit(Guid actor, Guid id, string action, string detail) =>
        _repository.AddAudit(new SecurityAudit { ActorId = actor, TargetId = id, Action = action, Detail = detail });

    private async Task<CustomerResult?> PersistAsync(CancellationToken ct)
    {
        try
        {
            await _repository.SaveAsync(ct);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return new(CustomerStatus.Conflict, "The customer was changed by another request.");
        }
        catch (DbUpdateException error) when
            (error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } conflict)
        {
            return new(CustomerStatus.Conflict, conflict.ConstraintName == "IX_Customers_CustomerCode"
                ? "The customer code already exists." : "The category name already exists.");
        }
    }

    private static CustomerResult Invalid(string message) => new(CustomerStatus.Invalid, message);
    private static CustomerResult Missing() => new(CustomerStatus.Missing, "The record does not exist.");
    private static CustomerResult Forbidden() => new(CustomerStatus.Forbidden, "The customer location is outside your zone scope.");
}

public enum CustomerStatus { Success, Invalid, Missing, Forbidden, Conflict }

public sealed record CustomerResult(CustomerStatus Status, string? Message = null,
    CustomerDetail? Customer = null, CategorySummary? Category = null, int Imported = 0);
