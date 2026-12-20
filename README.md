# ShoppingMall API

簡易購物網站的後端：登入、商品清單、訂單檢核、建立訂單、我的訂單。
重點放在**短時間大量交易時，庫存、餘額與訂單仍然正確**。

- 技術：ASP.NET Core（.NET 10）、xUnit v3
- 資料：全部存在記憶體，不需要資料庫；重新啟動後恢復初始值
- 前端：另一個專案 `shopping-mall-web`（Angular 22）

## 快速開始

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)（10.0.100 以上的 10.0 版本）。

```bash
dotnet run --project src/ShoppingMall.Api
```

看到 `Now listening on: http://localhost:5001` 就是啟動成功。**不需要設定任何金鑰**，開發環境會自動產生。

接著可以：

- 啟動前端（見 `shopping-mall-web` 的 README），或
- 打開 <http://localhost:5001/swagger> 直接測試 API

### 測試帳號

| 帳號 | 密碼 | 餘額 | 用途 |
|---|---|---|---|
| `demo` | `Mall-demo-7391` | 1,000,000 | 一般流程 |
| `poor` | `Mall-poor-7391` | 1,000 | 測試餘額不足 |

連續輸錯 5 次會鎖定帳號 5 分鐘，重新啟動即可解除。

### 在 Swagger 測試

1. 執行 `POST /api/auth/login`，複製回應的 `accessToken`
2. 按右上角 **Authorize** 貼上 token
3. 執行 `POST /api/orders/validate`，複製回應的 `validationToken`
4. 執行 `POST /api/orders`：內容與上一步相同，加上 `validationToken`；`Idempotency-Key` 填任一 UUID

### 執行測試

```bash
dotnet test
```

## API

除了登入，其他 API 都需要 `Authorization: Bearer <token>`。

| 方法 | 路徑 | 說明 |
|---|---|---|
| POST | `/api/auth/login` | 登入，取得 JWT（60 分鐘有效） |
| GET | `/api/account` | 可用餘額 |
| GET | `/api/products?page=1&pageSize=9` | 商品清單 |
| POST | `/api/orders/validate` | Step 2：檢核訂單，回傳摘要與 `validationToken`（5 分鐘有效） |
| POST | `/api/orders` | Step 3：建立訂單，必須帶 `Idempotency-Key` 標頭 |
| GET | `/api/orders?page=1&pageSize=10` | 我的訂單，由新到舊 |
| GET | `/api/orders/{orderId}` | 訂單明細 |

所有回應都是同一種格式 `ResponseData<T>`，內容的 `code` 與 HTTP 狀態碼相同：

```json
// 成功
{ "code": 200, "message": "Success", "isSuccess": true, "data": { } }

// 失敗
{
  "code": 422, "message": "庫存不足", "isSuccess": false, "data": null,
  "errorCode": "OUT_OF_STOCK",
  "errors": [{ "field": "items[0].quantity", "code": "OUT_OF_STOCK", "message": "庫存不足，剩餘 1 件" }],
  "traceId": "..."
}
```

失敗時不會回 200，所以前端與監控工具看狀態碼就知道結果。前端依 `errorCode` 判斷、依 `errors` 逐項顯示；`traceId` 可以對照後端日誌。

| 狀態碼 | 意義 |
|---|---|
| 400 | 請求格式錯誤（型別不對、未知欄位、缺少 `Idempotency-Key`） |
| 401 | 未登入、登入過期、帳號或密碼錯誤 |
| 404 | 找不到；查詢別人的訂單也回 404，不透露訂單是否存在 |
| 409 | 同一把 `Idempotency-Key` 送了不同的訂單內容 |
| 422 | 不符合業務規則（庫存不足、餘額不足、收件資料不正確、檢核已逾時） |
| 429 | 登入太頻繁或帳號鎖定 |

## 高併發設計

| 問題 | 做法 |
|---|---|
| 兩個人同時買最後一件 | 以商品為單位加鎖，檢查與扣庫存在同一把鎖內完成。買不同商品的人互不影響 |
| 同一帳戶同時下兩張單 | 以帳戶為單位加鎖，餘額不會重複使用 |
| 兩張訂單互相等待（死結） | 固定順序取鎖：先帳戶，再依商品代號排序 |
| 連點、斷線後重送 | 相同 `Idempotency-Key` 回傳原訂單，並帶 `Idempotent-Replayed: true`，不會再扣款 |
| 檢核後庫存或餘額改變 | 建單時在鎖內重新檢核，不信任先前的結果 |
| 檢核後價格改變 | `validationToken` 以 HMAC 簽章綁定當時的價格，價格不符就要求重新檢核 |
| 做到一半失敗 | 先算好所有結果，最後才一次修改；任何一項商品不通過，整張訂單都不成立 |

併發測試在 `tests/ShoppingMall.Tests/ConcurrencyTests.cs`。例如 1,000 個請求同時搶 20 件庫存，成功的訂單必須剛好 20 張。

## 安全設計

- 密碼以 BCrypt 雜湊；帳號不存在與密碼錯誤的回應相同，避免被猜出有哪些帳號
- 預設所有 API 都需要登入，新增 API 時忘記設定也不會公開
- 使用者身分只從 token 取得，價格只由後端決定，都不接受前端傳入
- 登入限流：每個 IP 每分鐘 10 次
- CORS 只允許白名單內的前端網址，不允許 `*`
- 本機開發使用 HTTP；其他環境啟用 HSTS 與 HTTPS 轉址
- 收件資料不寫入日誌，回應帶 `Cache-Control: no-store`

## 設定

| 環境變數 | 說明 |
|---|---|
| `Jwt__Key` | JWT 簽章金鑰 |
| `Validation__HmacKey` | `validationToken` 簽章金鑰 |
| `ASPNETCORE_HTTPS_PORT` | HTTPS 轉址的目標 port，例如 `443`。由程式自己提供 HTTPS 時會自動判斷，不用設定 |
| `Cors__AllowedOrigins__0` | 前端網址，例如 `https://shop.example.com`（預設 `http://localhost:4200`） |

金鑰需為 Base64、至少 32 bytes，而且兩把不同，可以用 `openssl rand -base64 32` 產生。
金鑰不會放進設定檔：開發環境每次啟動自動產生（所以重新啟動後要重新登入）；**其他環境沒有設定就拒絕啟動**，避免誤用不安全的預設值。

## 專案結構

```
src/ShoppingMall.Api/
├─ Controllers/     API 進入點，只處理 HTTP
├─ Services/        業務邏輯：OrderService（建單流程）、OrderValidator（8 項檢核規則）
├─ Repositories/    資料存取：介面與記憶體實作
├─ Infrastructure/  錯誤格式、JWT、加鎖、限流、CORS、初始資料
├─ Middleware/      CorrelationId、安全標頭
├─ Domain/、Dtos/   內部資料模型、對外的請求與回應格式
tests/ShoppingMall.Tests/
```

建議從 `Services/OrderService.cs` 的 `CreateAsync` 開始看，交易流程都在這裡。

