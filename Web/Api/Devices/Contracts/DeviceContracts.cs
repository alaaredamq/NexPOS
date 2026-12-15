using System.ComponentModel.DataAnnotations;

namespace Web.Api.Devices.Contracts;

/// <summary>One till in the list on the License page.</summary>
public sealed record TillDeviceDto
{
    public required int Id { get; init; }

    public required string Name { get; init; }

    /// <summary><c>Pending</c>: waiting for the till to enter its pairing code (holds a seat until the code expires). <c>Active</c>: paired.</summary>
    public required string State { get; init; }

    public required DateTime CreatedAt { get; init; }

    public DateTime? PairedAt { get; init; }

    /// <summary>Last time the till sold or asked to (updated every few minutes at most).</summary>
    public DateTime? LastSeenAt { get; init; }

    /// <summary>Pending only: when the pairing code stops working.</summary>
    public DateTime? PairingExpiresAt { get; init; }

    /// <summary>Active, but the licence now covers fewer PCs than are registered: this till is refused until a seat is freed or a bigger key is installed.</summary>
    public required bool Overflow { get; init; }
}

/// <summary>The package: how many PCs the licence covers and which tills use them. The store server itself is always the first seat.</summary>
public sealed record TillSeatsDto
{
    /// <summary>PCs the licence covers, the store server included.</summary>
    public required int Seats { get; init; }

    /// <summary>Seats for tills (<see cref="Seats"/> minus the server). Null in a build that does not enforce licences (no limit).</summary>
    public int? TillSeats { get; init; }

    /// <summary>Tills that hold a seat: paired ones plus pairing codes still open.</summary>
    public required int Used { get; init; }

    /// <summary>False in a Debug build.</summary>
    public required bool Enforced { get; init; }

    public required IReadOnlyList<TillDeviceDto> Devices { get; init; }
}

public sealed record PairingCodeRequest
{
    /// <summary>What to call the till ("Till 2", "Back counter").</summary>
    [Required]
    [StringLength(100, MinimumLength = 1)]
    public required string Name { get; init; }
}

public sealed record PairingCodeDto
{
    public required int DeviceId { get; init; }

    /// <summary>Shown once, as <c>XXXX-XXXX</c>. Type it on the extra PC; valid for 15 minutes, once.</summary>
    public required string Code { get; init; }

    public required DateTime ExpiresAt { get; init; }
}

/// <summary>The main PC's "other PCs may connect" switch.</summary>
public sealed record ShopNetworkDto
{
    public required bool Enabled { get; init; }

    /// <summary>False when the switch is on but Windows Firewall would still turn the other PCs away.</summary>
    public required bool FirewallOpen { get; init; }

    /// <summary>What to type on the other PC; the addresses are for when the name is not found.</summary>
    public required string ComputerName { get; init; }

    public required IReadOnlyList<string> Addresses { get; init; }
}

public sealed record ShopNetworkRequest
{
    public required bool Enabled { get; init; }
}

/// <summary>Which of the shop's PCs is asking.</summary>
public sealed record DeviceStatusDto
{
    /// <summary>True for the main PC itself.</summary>
    public required bool IsServer { get; init; }

    /// <summary>The name of the extra PC; null on the main PC.</summary>
    public string? Name { get; init; }
}
