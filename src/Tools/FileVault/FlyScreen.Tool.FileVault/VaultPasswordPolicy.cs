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

        var classCount = (hasLower ? 1 : 0) + (hasUpper ? 1 : 0) + (hasDigit ? 1 : 0) + (hasSpecial ? 1 : 0);
        var meets = classCount == 4 && len >= MinLength;

        // 满足硬性要求给较高基数，使「四类齐全 + 足够长度」能自然过 80
        var score = meets ? 52 : Math.Min(28, len * 3);

        // 字符类（未达标时仍可逐步加分）
        if (!meets)
        {
            if (hasLower) score += 8;
            if (hasUpper) score += 8;
            if (hasDigit) score += 8;
            if (hasSpecial) score += 8;
        }

        // 长度：超出 8 位后稳步加分（11 位约 +12，14 位约 +20）
        if (len > MinLength)
            score += Math.Min(24, (len - MinLength) * 4);

        // 多样性：独特字符越多越好（上限 20）
        score += Math.Min(20, unique.Count * 2);

        // 数字/特殊字符数量小加分
        if (digitCount >= 2) score += 4;
        if (digitCount >= 4) score += 4;
        if (specialCount >= 2) score += 4;

        // 轻量扣分：只惩罚真正糟糕的形态，避免误伤正常口令
        if (unique.Count <= 2) score = Math.Min(score, 25);
        if (maxRun >= 4) score -= 8;
        if (maxRun >= 6) score -= 10;

        // 连续序列：≥4 才扣；嵌在混合口令中只轻扣
        if (HasSequentialRun(password, 4))
            score -= meets ? 6 : 12;

        // 常见弱口令片段：整串命中重扣，仅包含则轻扣
        if (IsEntirelyCommonPattern(password))
            score = Math.Min(score, 20);
        else if (ContainsCommonPattern(password))
            score -= meets ? 4 : 12;

        if (!meets)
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
        foreach (var p in CommonPatterns)
        {
            if (lower.Contains(p, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static bool IsEntirelyCommonPattern(string password)
    {
        var lower = password.ToLowerInvariant();
        foreach (var p in CommonPatterns)
        {
            if (lower.Equals(p, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    private static readonly string[] CommonPatterns =
    [
        "password", "passwd", "123456", "qwerty", "abc123", "letmein",
        "admin", "welcome", "iloveyou", "monkey", "dragon", "master",
        "flyscreen", "保险箱"
    ];
}
