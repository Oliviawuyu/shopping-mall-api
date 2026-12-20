# ShoppingMall API

簡易購物網站的後端：登入、商品清單、訂單檢核、建立訂單、我的訂單。
重點放在**短時間大量交易時，庫存、餘額與訂單仍然正確**。

- 技術：ASP.NET Core（.NET 10）、xUnit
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

### 為什麼需要兩種鎖，Key 又要檢查兩次

這三個問題都來自「先讀取、再修改」之間被其他請求插隊，但各自需要不同的保護：

| 保護 | 少了它會發生什麼 | 為什麼其他保護擋不住 |
|---|---|---|
| **商品鎖**（庫存） | 庫存剩 1 件，兩人都讀到 1，結果賣出 2 件 | 兩人的帳戶不同，帳戶鎖不會讓他們互相等待 |
| **帳戶鎖**（餘額） | 餘額 10,000，同時買 A、B 各 1,000。兩張都讀到 10,000、都寫回 9,000，少扣一筆 | 商品不同，商品鎖不會讓它們互相等待 |
| **鎖內再檢查一次 Key** | 兩個相同的請求都通過第一次檢查，先後取得鎖，建立兩張訂單 | 鎖只能讓請求排隊，不能阻止第二個再做一次 |

鎖外的第一次檢查是為了速度：一般的重送不必排隊，就能直接拿到原訂單。

### 併發測試

位於 `tests/ShoppingMall.Tests/ConcurrencyTests.cs`，所有訂單先完成檢核，再同時送出：

| 情境 | 必須符合的結果 |
|---|---|
| 1,000 個請求搶 20 件 | 剛好 20 張成功，庫存為 0 |
| 同一帳戶同時送 10 張，餘額只夠 3 張 | 3 張成功，餘額不會變成負數 |
| 同一帳戶同時買不同商品，共 1,000 張 | 每一張都有扣款 |
| 同一把 Key 同時送 20 次 | 只有 1 張訂單，只扣款一次 |
| 以相反順序購買兩種商品 | 不會死結 |
| 部分商品庫存不足 | 整張訂單不成立，其他商品也不扣庫存 |

只執行併發測試：

```bash
dotnet test --filter ConcurrencyTests
```

### 擴充到多台主機

鎖與資料都在單一主機的記憶體中。若要部署多台主機，需改用共用的資料庫：以交易搭配條件更新（`WHERE Stock >= @quantity`）扣庫存，並對「使用者 + `Idempotency-Key`」加上唯一索引。

多台主機不一定需要 Redis，資料庫就能保證正確。以下情況才會加上：

| 情境 | Redis 的用途 |
|---|---|
| 商品清單的查詢量大，資料庫負擔過重 | 快取商品資料，減少查詢 |
| 登入限流與帳號鎖定需要跨主機計算 | 共用計數，並設定自動過期 |
| 秒殺，瞬間大量請求搶同一個商品 | 先在 Redis 預扣庫存，擋下大部分請求，只讓搶到的進入資料庫 |

Redis 的資料可能遺失，所以庫存、餘額與訂單仍以資料庫為準；預扣後若訂單建立失敗，需把庫存補回。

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

