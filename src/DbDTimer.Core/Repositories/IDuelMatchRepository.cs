using DbDTimer.Core.Models;

namespace DbDTimer.Core.Repositories;

public interface IDuelMatchRepository
{
    int Add(DuelMatch match);

    DuelMatch? GetById(int id);

    IReadOnlyList<DuelMatch> GetAll();

    void Update(DuelMatch match);

    void Delete(int id);
}
