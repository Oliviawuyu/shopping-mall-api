using Microsoft.AspNetCore.Mvc;
using ShoppingMall.Api.Dtos;
using ShoppingMall.Api.Repositories;

namespace ShoppingMall.Api.Controllers;

[Route("api/products")]
public sealed class ProductsController(IProductRepository products) : ApiControllerBase
{
    /// <summary>商品清單。需登入。</summary>
    [HttpGet]
    public IEnumerable<ProductResponse> GetAll() => products.GetAll().Select(ProductResponse.From);
}
