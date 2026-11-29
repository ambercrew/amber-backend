namespace Amber.Domain.Users.Repositories;

/// <summary>What an access token is checked against: its session and the user it belongs to.</summary>
public record SessionAuthState(string Username, DateTime SignOutDate, DateTime? RevokedAt);
