using Amber.Domain.Users.ValueObjects;
using LiteBus.Queries.Abstractions;

namespace Amber.Application.Sync.Queries.PullChangesQuery;

public record PullChangesQuery(long SinceServerSeq, UserId UserId) : IQuery<PullChangesPageDto>;
