using System.ComponentModel.DataAnnotations;

namespace Application.DTOs.Sales
{
    public class CheckoutRequest
    {
        // CartId is optional - if not provided, items will be used to create a cart
        public int? CartId { get; set; }
        
        // Items to create cart from (used when CartId is not provided)
        public List<CheckoutItemRequest>? Items { get; set; }
        
        /// <summary>
        /// Customer ID. Use 0 or null for walk-in customers (no specific customer).
        /// Nullable so the client can send "customerId": null for walk-in without the
        /// whole request failing to bind (a null can't deserialize into a non-nullable int).
        /// </summary>
        public int? CustomerId { get; set; }
        
        public int UserId { get; set; } // User/Cashier processing the checkout
        
        public decimal TotalAmount { get; set; }
        
        public decimal? AmountPaid { get; set; } // How much customer actually paid (for change calculation)
        
        /// <summary>
        /// Ignored when <see cref="AddToDebt"/> is true - the server resolves the "Customer
        /// Debt" system payment method itself so the client never has to know its id.
        /// </summary>
        public int PaymentMethodId { get; set; }

        /// <summary>
        /// When true, this sale is placed on the customer's account instead of being paid for
        /// now: the total is added to the customer's debt balance rather than collected as
        /// payment. Requires a real customer (not walk-in/CustomerId null or 0).
        /// </summary>
        public bool AddToDebt { get; set; }

        /// <summary>
        /// With <see cref="AddToDebt"/>: the part of the total the customer pays now, by <see cref="PaymentMethodId"/> (cash, card, a
        /// Whish transfer ...). Only the rest goes on the customer's account. Null or 0 puts the whole sale on the account; it must be
        /// less than the total (paying all of it is a normal sale). Ignored without <see cref="AddToDebt"/>.
        /// </summary>
        public decimal? PaidNow { get; set; }

        /// <summary>The payment provider's own number for this payment (e.g. the Whish transfer number), when the cashier typed one.</summary>
        [StringLength(100)]
        public string? PaymentReference { get; set; }

        /// <summary>A paid online Whish payment request that pays for this sale (step 2). Linked to the order in the checkout transaction.</summary>
        public int? WalletPaymentRequestId { get; set; }

        /// <summary>
        /// For money paid in cash: the notes handed over and the change given, per currency ($10 and 800,000 LBP, change 88,000 LBP).
        /// Null or empty means the exact amount in the sale's currency. Ignored when the sale is not paid in cash.
        /// </summary>
        public List<CashPart>? Cash { get; set; }

        public decimal? DiscountAmount { get; set; }
        
        public string? DiscountCode { get; set; }
        
        public decimal? DiscountPercentage { get; set; }
        
        public string? Notes { get; set; }
        
        public int CurrencyId { get; set; } = 1; // Default to USD
        
        public bool PrintReceipt { get; set; } = true;

        /// <summary>
        /// Cashier override: complete the sale even if a product doesn't have enough stock on hand
        /// (stock is floored at zero). Set by the POS after the cashier confirms the
        /// insufficient-stock warning.
        /// </summary>
        public bool AllowInsufficientStock { get; set; }
    }
    
    /// <summary>Cash in one currency: what the customer handed over and what they got back.</summary>
    public sealed record CashPart(int CurrencyId, decimal Received, decimal Change);

    public class CheckoutItemRequest
    {
        public int ProductId { get; set; }
        public decimal Quantity { get; set; }
        public decimal Price { get; set; }
        
        /// <summary>
        /// Weight or volume amount for products sold by weight/volume (e.g., 0.5 for 500g or 0.5L).
        /// Null for products sold by piece.
        /// </summary>
        public decimal? WeightOrVolume { get; set; }
    }
}
