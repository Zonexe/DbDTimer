using DbDTimer.Core.Models;

namespace DbDTimer.Core.Repositories;

public interface IPlayerRepository
{
    int Add(Player player);

    Player? GetById(int id);

    Player? GetByNickname(string nickname);

    IReadOnlyList<Player> GetAll();

    void Update(Player player);

    void Delete(int id);
}
