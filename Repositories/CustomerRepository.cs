using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using NetTopologySuite.Geometries;
using VisitorTracking.Api.Data;
using VisitorTracking.Api.DTOs;
using VisitorTracking.Api.Models;

namespace VisitorTracking.Api.Repositories;

public class CustomerRepository(AppDbContext context, FieldVisibility visibility) : ICustomerRepository
{
    private readonly AppDbContext _context = context;
    public FieldScope Scope => visibility.Current;
    private IQueryable<Customer> Visible => visibility.Customers(_context.Customers, Scope);

    public async Task<IEnumerable<Customer>> GetAllAsync()
    {
        return await Visible.AsNoTrackingWithIdentityResolution()
            .Include(c => c.Zone)
            .ToListAsync();
    }

    public async Task<Customer> AddAsync(Customer customer)
    {
        _context.Customers.Add(customer);
        await _context.SaveChangesAsync();
        return customer;
    }

    public async Task<SecurityPage<CustomerSummary>> ListAsync(CustomerSearch search, CancellationToken ct)
    {
        var query = Filter(search);
        var total = await query.CountAsync(ct);
        var items = await Sort(query, search.Sort).Skip((search.Page - 1) * search.PageSize).Take(search.PageSize)
            .Select(c => new CustomerSummary(c.Id, c.CustomerCode, c.Name,
                c.Category == null ? null : c.Category.Name, c.Zone == null ? null : c.Zone.Name, c.IsActive, c.CreatedAt))
            .ToListAsync(ct);
        return new(items, total, search.Page, search.PageSize);
    }

    public async Task<CustomerDetail?> ReadAsync(Guid id, CancellationToken ct)
    {
        var customer = await Project(Visible.AsNoTracking().Where(c => c.Id == id)).SingleOrDefaultAsync(ct);
        return customer?.ToDetail();
    }

    public async Task<List<CustomerDetail>> ExportAsync(CustomerSearch search, int limit, CancellationToken ct)
    {
        var rows = await Project(Sort(Filter(search), search.Sort).Take(limit)).ToListAsync(ct);
        return rows.Select(row => row.ToDetail()).ToList();
    }

    public async Task<List<CustomerMarker>> MapAsync(double west, double south, double east, double north, CancellationToken ct)
    {
        var viewport = _context.Customers.FromSqlInterpolated($"""
            SELECT c.*, c.xmin FROM "Customers" c
            WHERE c."IsActive" AND c."Location" IS NOT NULL AND (
                "Location"::geometry && ST_MakeEnvelope({west}, {south}, {(east >= west ? east : 180)}, {north}, 4326)
                OR ({east < west} AND "Location"::geometry && ST_MakeEnvelope(-180, {south}, {east}, {north}, 4326))
            )
            """);
        var rows = await visibility.Customers(viewport, Scope).AsNoTracking().OrderBy(c => c.CustomerCode).Take(501)
            .Select(c => new { c.Id, c.Name, c.Location }).ToListAsync(ct);
        return rows.Where(c => c.Location is { IsEmpty: false })
            .Select(c => new CustomerMarker(c.Id, c.Name, c.Location!.Y, c.Location.X)).ToList();
    }

    public async Task<IDbContextTransaction> BeginLocationWriteAsync(CancellationToken ct)
    {
        var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            // Zone updates cannot change boundaries during a point lookup and customer write.
            await _context.Database.ExecuteSqlRawAsync("""LOCK TABLE "Zones" IN SHARE MODE""", ct);
            return transaction;
        }
        catch
        {
            await transaction.DisposeAsync();
            throw;
        }
    }

    public Task<Guid?> FindZoneAsync(double longitude, double latitude, CancellationToken ct) =>
        _context.Database.SqlQuery<Guid?>($"""
            SELECT find_customer_zone(ST_SetSRID(ST_MakePoint({longitude}, {latitude}), 4326)) AS "Value"
            """).SingleAsync(ct);

    public Task<Customer?> FindAsync(Guid id, CancellationToken ct) =>
        Visible.SingleOrDefaultAsync(c => c.Id == id, ct);

    public async Task<bool> IsZoneVisibleAsync(Guid? id, CancellationToken ct) =>
        !Scope.IsRestricted || (id.HasValue && await visibility.ZoneIds(Scope).ContainsAsync(id.Value, ct));

    public Task<bool> IsVisitorEligibleAsync(Guid id, Guid? zoneId, CancellationToken ct) =>
        _context.Users.AnyAsync(u => u.Id == id && AppDbContext.VisitorCanServeZone(u.Id, zoneId), ct);

    public Task<bool> CategoryExistsAsync(Guid id, CancellationToken ct) =>
        _context.CustomerCategories.AnyAsync(c => c.Id == id, ct);

    public Task<List<CategorySummary>> ListCategoriesAsync(CancellationToken ct) =>
        _context.CustomerCategories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new CategorySummary(c.Id, c.Name)).ToListAsync(ct);

    public Task<List<CustomerZoneOption>> ListZonesAsync(CancellationToken ct)
    {
        var visible = Visible;
        return _context.Zones.AsNoTracking().Where(z => visible.Any(c => c.ZoneId == z.Id))
            .OrderBy(z => z.Name).ThenBy(z => z.Code).Select(z => new CustomerZoneOption(z.Id, z.Name)).ToListAsync(ct);
    }

    public Task<CustomerCategory?> FindCategoryAsync(Guid id, CancellationToken ct) =>
        _context.CustomerCategories.SingleOrDefaultAsync(c => c.Id == id, ct);

    public void Add(Customer customer) => _context.Customers.Add(customer);
    public void AddCategory(CustomerCategory category) => _context.CustomerCategories.Add(category);
    public void AddAudit(SecurityAudit audit) => _context.SecurityAudits.Add(audit);
    public Task SaveAsync(CancellationToken ct) => _context.SaveChangesAsync(ct);

    private IQueryable<Customer> Filter(CustomerSearch search)
    {
        var query = Visible.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(search.Search))
        {
            var escaped = search.Search.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
            var pattern = $"%{escaped}%";
            query = query.Where(c => EF.Functions.ILike(c.CustomerCode, pattern) || EF.Functions.ILike(c.Name, pattern)
                || EF.Functions.ILike(c.FirstName, pattern) || EF.Functions.ILike(c.LastName, pattern)
                || EF.Functions.ILike(c.Mobile, pattern) || EF.Functions.ILike(c.Phone, pattern));
        }
        if (search.Active.HasValue)
            query = query.Where(c => c.IsActive == search.Active);
        if (search.CategoryId.HasValue)
            query = query.Where(c => c.CategoryId == search.CategoryId);
        if (search.ZoneId.HasValue)
            query = query.Where(c => c.ZoneId == search.ZoneId);
        if (search.Unassigned)
            query = query.Where(c => c.ZoneId == null);
        return query;
    }

    private static IOrderedQueryable<Customer> Sort(IQueryable<Customer> query, string sort) => sort switch
    {
        "name" => query.OrderBy(c => c.Name).ThenBy(c => c.CustomerCode),
        "-name" => query.OrderByDescending(c => c.Name).ThenBy(c => c.CustomerCode),
        "created" => query.OrderBy(c => c.CreatedAt).ThenBy(c => c.CustomerCode),
        "-created" => query.OrderByDescending(c => c.CreatedAt).ThenBy(c => c.CustomerCode),
        "-code" => query.OrderByDescending(c => c.CustomerCode),
        _ => query.OrderBy(c => c.CustomerCode)
    };

    private static IQueryable<CustomerRow> Project(IQueryable<Customer> query) =>
        query.Select(c => new CustomerRow(new CustomerSummary(c.Id, c.CustomerCode, c.Name,
            c.Category == null ? null : c.Category.Name, c.Zone == null ? null : c.Zone.Name, c.IsActive, c.CreatedAt),
            c.FirstName, c.LastName, c.BusinessName, c.Mobile, c.Phone, c.Address, c.PostalCode, c.CategoryId, c.ZoneId,
            c.Description, c.Location, c.AssignedVisitor == null ? null : new FieldOption(c.AssignedVisitor.Id,
                c.AssignedVisitor.FullName == "" ? c.AssignedVisitor.Username : c.AssignedVisitor.FullName)));

    private sealed record CustomerRow(CustomerSummary Summary, string FirstName, string LastName, string BusinessName,
        string Mobile, string Phone, string Address, string PostalCode, Guid? CategoryId, Guid? ZoneId, string Description,
        Point? Point, FieldOption? AssignedVisitor)
    {
        public CustomerDetail ToDetail() => new(Summary, FirstName, LastName, BusinessName, Mobile, Phone, Address,
            PostalCode, CategoryId, ZoneId, Description, Point is { IsEmpty: false } ? Point.Y : null,
            Point is { IsEmpty: false } ? Point.X : null, AssignedVisitor);
    }
}
