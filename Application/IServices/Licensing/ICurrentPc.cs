namespace Application.IServices.Licensing
{
    /// <summary>Which of the shop's PCs the work in hand is for. Everything that is not a request from an extra PC is the main PC's.</summary>
    public interface ICurrentPc
    {
        /// <summary>The extra PC's id in <c>TillDevices</c>; null on the main PC.</summary>
        int? Id { get; }

        /// <summary>The name the administrator gave the extra PC; null on the main PC.</summary>
        string? Name { get; }
    }
}
