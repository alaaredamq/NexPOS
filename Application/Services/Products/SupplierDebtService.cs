using Application.IServices.Products;
using Core.Auditing;
using Core.Entities.Products;
using Core.Enum;
using Core.IRepositories.Products;

namespace Application.Services.Products;

/// <summary>
/// Hand corrections of a supplier's balance (in the supplier's own currency). Payments are payment vouchers
/// (<see cref="Application.IServices.Finance.IVoucherService"/>), which move the money too.
/// </summary>
public class SupplierDebtService : ISupplierDebtService
{
    private readonly ISupplierDebtTransactionRepository _transactionRepo;
    private readonly ISupplierRepository _supplierRepo;
    private readonly IAuditTrail? _audit;

    public SupplierDebtService(ISupplierDebtTransactionRepository transactionRepo, ISupplierRepository supplierRepo, IAuditTrail? audit = null)
    {
        _transactionRepo = transactionRepo;
        _supplierRepo = supplierRepo;
        _audit = audit;
    }

    public async Task<List<SupplierDebtTransaction>> GetTransactionsAsync(int supplierId)
        => await _transactionRepo.GetBySupplierIdAsync(supplierId);

    public async Task<SupplierDebtTransaction> AddManualTransactionAsync(int supplierId, int userId, decimal signedAmount, string? note)
    {
        var supplier = await _supplierRepo.GetByIdAsync(supplierId);

        var transaction = new SupplierDebtTransaction(supplierId, userId, signedAmount, SupplierDebtTransactionType.ManualAdjustment, note);
        await _transactionRepo.SaveAsync(transaction);

        supplier.Balance += signedAmount;
        await _supplierRepo.SaveAsync(supplier);

        _audit?.LogBusiness(AuditActions.DebtAdjusted,
            $"Supplier '{supplier.Name}' balance corrected by {signedAmount:+0.##;-0.##}: {note}", nameof(SupplierDebtTransaction),
            entityId: transaction.Id, entityLabel: supplier.Name, details: new { supplierId, signedAmount, note });
        return transaction;
    }
}
