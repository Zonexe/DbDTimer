using DbDTimer.Core.Models;

namespace DbDTimer.Core.Repositories;

/// <summary>Persistence abstraction for match history.</summary>
public interface IMatchRepository
{
    void Add(MatchRecord record);

    IReadOnlyList<MatchRecord> GetAll();
}
