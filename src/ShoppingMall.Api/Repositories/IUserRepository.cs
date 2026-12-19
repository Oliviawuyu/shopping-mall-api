using ShoppingMall.Api.Domain;

namespace ShoppingMall.Api.Repositories;

public interface IUserRepository
{
    /// <summary>以帳號查詢，區分大小寫（Ordinal）。</summary>
    bool TryGet(string username, out User user);
}
