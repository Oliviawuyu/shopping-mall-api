using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IAccountRepository
{
    bool TryGet(string username, out Account account);
}
