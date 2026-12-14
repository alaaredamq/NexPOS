using Application.IServices.Products;
using Core.Entities.Products;
using Core.IRepositories.Products;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Products;

/// <summary>A supplier's currency cannot change while they have a balance (owed either way).</summary>
public sealed class SupplierCurrencyLockedException(decimal balance)
    : InvalidOperationException("Settle the supplier's balance before changing their currency.")
{
    public decimal Balance { get; } = balance;
}

public class SupplierService : ISupplierService
{
    private readonly ISupplierRepository _repo;

    public SupplierService(ISupplierRepository repo)
    {
        _repo = repo;
    }

    public async Task<List<Supplier>> GetAllAsync()
    {
        return (await _repo.GetAllAsync()).OrderBy(x => x.OrderNumber).ToList();
    }

    public async Task<Supplier> GetByIdAsync(int id)
    {
        return await _repo.GetByIdAsync(id);
    }

    public async Task<Supplier> CreateAsync(Supplier supplier)
    {
        return await _repo.SaveAsync(supplier);
    }

    public async Task UpdateAsync(int id, Supplier supplier)
    {
        var existing = await _repo.GetByIdAsync(id);
        // The balance is a number in the supplier's currency: switching the currency under it would turn $500 owed into 500 LBP.
        if (existing.CurrencyId != supplier.CurrencyId && existing.Balance != 0)
            throw new SupplierCurrencyLockedException(existing.Balance);
        existing.Name = supplier.Name;
        existing.Email = supplier.Email;
        existing.Phone = supplier.Phone;
        existing.Address = supplier.Address;
        existing.City = supplier.City;
        existing.Country = supplier.Country;
        existing.PostalCode = supplier.PostalCode;
        existing.VatNumber = supplier.VatNumber;
        existing.IsActive = supplier.IsActive;
        existing.CurrencyId = supplier.CurrencyId;
        existing.DiscountRate = supplier.DiscountRate;
        await _repo.SaveAsync(existing);
    }

    public async Task DeleteAsync(int id)
    {
        var existing = await _repo.GetByIdAsync(id);

        if (existing.Balance != 0)
        {
            throw new InvalidOperationException(
                $"There is an outstanding balance of {Math.Abs(existing.Balance):N2} with this supplier. Settle it before deleting, or deactivate the supplier instead.");
        }

        try
        {
            await _repo.DeleteAsync(existing);
        }
        catch (Exception ex) when (ex is DbUpdateException or InvalidOperationException)
        {
            // Products (including soft-deleted ones kept for sales history) or debt records still point at this supplier.
            throw new InvalidOperationException(
                "This supplier is still referenced by products (including deleted ones kept for sales history) or debt records, so it can't be removed. Deactivate it instead.", ex);
        }
    }
}


