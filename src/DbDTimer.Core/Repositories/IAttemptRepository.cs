using DbDTimer.Core.Models;

namespace DbDTimer.Core.Repositories;

public interface IAttemptRepository
{
    int Add(Attempt attempt);

    IReadOnlyList<Attempt> GetByMatchId(int matchId);

    IReadOnlyList<Attempt> GetAll();

    int GetNextAttemptNumber(int matchId);

    void Update(Attempt attempt);

    void Delete(int id);
}
