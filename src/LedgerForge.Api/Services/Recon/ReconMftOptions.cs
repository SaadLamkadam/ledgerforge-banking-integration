namespace LedgerForge.Api.Services.Recon;

public sealed class ReconMftOptions
{
    public string RootDirectory { get; init; } = Path.Combine(AppContext.BaseDirectory, "mft");
    public string AckDirectory => Path.Combine(RootDirectory, "ack");
    public string DeadLetterDirectory => Path.Combine(RootDirectory, "dead-letter");
    public int MaxPickupAttempts { get; init; } = 3;
    public TimeSpan InitialBackoff { get; init; } = TimeSpan.FromMilliseconds(50);
}
