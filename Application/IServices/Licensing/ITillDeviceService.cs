using Application.DTOs.Licensing;

namespace Application.IServices.Licensing
{
    /// <summary>
    /// The PCs allowed to sell through this store server, and the licence's seat count that limits them. The server PC itself is
    /// the first seat and is never registered; an extra PC runs Coduo POS in connector mode and pairs once with a one-time code.
    /// Seats are decided here, offline, from the signed key: never by the cloud.
    /// </summary>
    public interface ITillDeviceService
    {
        Task<TillSeatsInfo> GetSeatsAsync(CancellationToken ct = default);

        /// <summary>Reserves a seat for a new till and returns its pairing code (valid <see cref="TillDeviceService.CodeLifetime"/>).</summary>
        Task<IssuePairingResult> IssuePairingCodeAsync(string name, CancellationToken ct = default);

        /// <summary>
        /// Called by the extra PC itself (no login). Exchanges a proof that it knows an open code (<see cref="Common.Licensing.PairingProof"/>,
        /// bound to this server's certificate) for the device token. <paramref name="clientKey"/> (the caller's address) throttles
        /// guessing: too many wrong ones in a row are refused for a while.
        /// </summary>
        Task<PairResult> PairAsync(string? nonce, string? proof, string certificateSha256, string clientKey, CancellationToken ct = default);

        /// <summary>Removes a till (or cancels an unused code) and frees its seat. False if there is no such till.</summary>
        Task<bool> RevokeAsync(int id, CancellationToken ct = default);

        /// <summary>Whether the PC presenting <paramref name="token"/> is one of this shop's and still has a seat.</summary>
        Task<TillCheck> CheckAccessAsync(string? token, CancellationToken ct = default);
    }
}
