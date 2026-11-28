namespace FlyScreen.Tool.FileVault;

/// <summary>主密码强度策略（创建保险箱时强制；分数 &gt; 80 才可启用）。</summary>
public static class VaultPasswordPolicy
{
    public const int MinLength = 8;

    /// <summary>启用门槛：分数必须严格大于此值。</summary>
    public const int MinAcceptableScore = 80;

    public enum StrengthLevel
    {
        None = 0,
        Weak = 1,
        Medium = 2,
        Strong = 3
    }

    public static bool MeetsRequirements(string? password)
    {
        if (string.IsNullOrEmpty(password) || password.Length < MinLength)
            return false;

        var hasUpper = false;
        var hasLower = false;
        var hasDigit = false;
        var hasSpecial = false;
        foreach (var c in password)
        {
            if (char.IsUpper(c)) hasUpper = true;
            else if (char.IsLower(c)) hasLower = true;
            else if (char.IsDigit(c)) hasDigit = true;
            else if (!char.IsWhiteSpace(c)) hasSpecial = true;
        }

        return hasUpper && hasLower && hasDigit && hasSpecial;
    }

    /// <summary>计算 0–100 强度分。1–60 弱，60–80 中，&gt;80 强。</summary>
    public static int ComputeScore(string? password)
    {
        if (string.IsNullOrEmpty(password))
            return 0;

        var len = password.Length;
        var hasUpper = false;
        var hasLower = false;
        var hasDigit = false;
        var hasSpecial = false;
        var digitCount = 0;
        var specialCount = 0;
        var unique = new HashSet<char>();
        var maxRun = 1;
        var run = 1;

        for (var i = 0; i < len; i++)
        {
            var c = password[i];
            unique.Add(c);
            if (char.IsUpper(c)) hasUpper = true;
            else if (char.IsLower(c)) hasLower = true;
            else if (char.IsDigit(c)) { hasDigit = true; digitCount++; }
            else if (!char.IsWhiteSpace(c)) { hasSpecial = true; specialCount++; }

            if (i > 0 && c == password[i - 1])
            {
                run++;
                if (run > maxRun) maxRun = run;
            }
            else run = 1;
        }

        // 长度：约 0–32（8→16，12→24，16+→32）
        var score = Math.Min(32, len * 2);

        // 字符类：0–40（四类齐全拿满）
        if (hasLower) score += 10;
        if (hasUpper) score += 10;
        if (hasDigit) score += 10;
        if (hasSpecial) score += 10;

        // 多样性：0–18
        score += (int)Math.Round(18.0 * unique.Count / Math.Max(len, 1));

        // 加分：更长 / 更多数字与特殊字符
        if (len >= 12) score += 5;
        if (len >= 16) score += 5;
        if (digitCount >= 2) score += 3;
        if (specialCount >= 2) score += 5;

        // 扣分：重复串、简单序列、常见词
        if (unique.Count == 1) score = Math.Min(score, 15);
        if (maxRun >= 3) score -= 10;
        if (maxRun >= 5) score -= 10;
        if (HasSequentialRun(password, 3)) score -= 12;
        if (ContainsCommonPattern(password)) score -= 20;

        // 未满足硬性要求时封顶在弱档，避免「缺一类仍显示中/强」
        if (!MeetsRequirements(password))
            score = Math.Min(score, 60);

        return Math.Clamp(score, 0, 100);
    }

    public static StrengthLevel GetLevel(int score)
    {
        if (score <= 0) return StrengthLevel.None;
        if (score <= 60) return StrengthLevel.Weak;
        if (score <= 80) return StrengthLevel.Medium;
        return StrengthLevel.Strong;
    }

    public static StrengthLevel GetLevel(string? password) => GetLevel(ComputeScore(password));

    public static bool IsAcceptable(string? password)
        => MeetsRequirements(password) && ComputeScore(password) > MinAcceptableScore;

    /// <summary>
    /// 三段进度填充比例（弱 0–60、中 60–80、强 80–100），便于 UI 画胶囊条。
    /// </summary>
    public static void GetSegmentFills(int score, out double weak, out double medium, out double strong)
    {
        score = Math.Clamp(score, 0, 100);
        weak = Math.Clamp(score / 60.0, 0, 1);
        medium = score <= 60 ? 0 : Math.Clamp((score - 60) / 20.0, 0, 1);
        strong = score <= 80 ? 0 : Math.Clamp((score - 80) / 20.0, 0, 1);
    }

    public static bool TryValidate(string? password, out string errorKey)
    {
        errorKey = "";
        if (string.IsNullOrEmpty(password))
        {
            errorKey = "Tool.FileVault.PasswordEmpty";
            return false;
        }

        if (password.Length < MinLength)
        {
            errorKey = "Tool.FileVault.PasswordTooShort";
            return false;
        }

        if (!MeetsRequirements(password))
        {
            errorKey = "Tool.FileVault.PasswordRequirements";
            return false;
        }

        if (ComputeScore(password) <= MinAcceptableScore)
        {
            errorKey = "Tool.FileVault.PasswordTooWeak";
            return false;
        }

        return true;
    }

    private static bool HasSequentialRun(string password, int runLength)
    {
        if (password.Length < runLength) return false;
        for (var i = 0; i <= password.Length - runLength; i++)
        {
            var asc = true;
            var desc = true;
            for (var j = 1; j < runLength; j++)
            {
                var prev = char.ToLowerInvariant(password[i + j - 1]);
                var cur = char.ToLowerInvariant(password[i + j]);
                if (cur != prev + 1) asc = false;
                if (cur != prev - 1) desc = false;
            }
            if (asc || desc) return true;
        }
        return false;
    }

    private static bool ContainsCommonPattern(string password)
    {
        var lower = password.ToLowerInvariant();
        ReadOnlySpan<string> patterns =
        [
            "password", "passwd", "123456", "qwerty", "abc123", "letmein",
            "admin", "welcome", "iloveyou", "monkey", "dragon", "master",
            "flyscreen", "保险箱"
        ];
        foreach (var p in patterns)
        {
            if (lower.Contains(p, StringComparison.Ordinal))
                return true;
        }
        return false;
    }
}
