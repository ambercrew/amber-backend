namespace Amber.Application.Sync.Dto;

/// <summary>The server seqs a push wrote: every one after <paramref name="PreviousServerSeq" /> up to <paramref name="LastServerSeq" />.</summary>
public record PushedChangesDto(long PreviousServerSeq, long LastServerSeq);
