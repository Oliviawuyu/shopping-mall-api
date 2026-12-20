namespace ShoppingMall.Api.Infrastructure.Security;

/// <summary>
/// 密碼雜湊使用 BCrypt（套件 BCrypt.Net-Next，OWASP 認可的演算法）。
/// salt 由套件自動產生並存在雜湊字串裡，比對也由套件處理，不自己實作加密細節。
/// work factor 12（2^12 輪），一次比對約 0.3 秒：正常登入感覺不到，暴力破解則非常慢。
/// 限制：BCrypt 只使用密碼的前 72 bytes，所以登入的密碼長度上限設為 72。
/// </summary>
public static class PasswordHasher
{
    public const int WorkFactor = 12;
    public const int MaxPasswordBytes = 72;

    /// <summary>
    /// 帳號不存在時用來比對的假雜湊（隨機密碼產生，沒有人知道原文），讓回應時間與帳號存在時接近，避免帳號列舉。
    /// </summary>
    public const string DummyHash = "$2a$12$mGrlfrO4wJxC84w2TZ/.jeiENX5RsfyQN7BLUUwqyaGxVS.l.Jz7u";

    public static string Hash(string password)
    {
        return BCrypt.Net.BCrypt.HashPassword(password, WorkFactor);
    }

    public static bool Verify(string password, string hash)
    {
        try
        {
            return BCrypt.Net.BCrypt.Verify(password, hash);
        }
        catch (Exception e) when (e is BCrypt.Net.SaltParseException or ArgumentException)
        {
            // 雜湊格式錯誤（套件依情況拋出不同例外，ArgumentOutOfRangeException 也屬於 ArgumentException）：
            // 視為比對失敗，不讓例外變成 500
            return false;
        }
    }
}
