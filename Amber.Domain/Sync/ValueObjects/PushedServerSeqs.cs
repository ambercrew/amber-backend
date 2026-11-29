namespace Amber.Domain.Sync.ValueObjects;

/// <summary>
/// The server seqs a push wrote, one unbroken run after <paramref name="Previous" />, so a client
/// whose pull cursor is at <paramref name="Previous" /> can skip to <paramref name="Last" />
/// instead of pulling its own cells back. Equal when the push wrote nothing.
/// </summary>
public record PushedServerSeqs(long Previous, long Last);
