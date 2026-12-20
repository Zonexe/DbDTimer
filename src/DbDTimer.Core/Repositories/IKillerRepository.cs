using DbDTimer.Core.Models;

namespace DbDTimer.Core.Repositories;

public interface IKillerRepository
{
    int Add(Killer killer);

    Killer? GetById(int id);

    IReadOnlyList<Killer> GetAll();

    void Update(Killer killer);

    void Delete(int id);
}
