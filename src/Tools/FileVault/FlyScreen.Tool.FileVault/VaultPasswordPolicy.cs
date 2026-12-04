using System.Text.RegularExpressions;

namespace FlyScreen.Tool.FileVault;

/// <summary>V2 口令策略：熵门槛（四词短语或高熵串），不再要求符号复杂度。</summary>
public static class VaultPasswordPolicy
{
    public const int MinEntropyBits = 40;
    public const int MinWords = 4;

    /// <summary>启用门槛：分数必须严格大于此值（对齐四词 / ≥40 bit）。</summary>
    public const int MinAcceptableScore = 80;

    public enum StrengthLevel
    {
        None = 0,
        Weak = 1,
        Medium = 2,
        Strong = 3
    }

    public static bool MeetsRequirements(string? password) => IsAcceptableV2(password);

    public static bool IsAcceptableV2(string? pwd)
    {
        if (string.IsNullOrWhiteSpace(pwd)) return false;
        var s = pwd.Trim();
        if (IsCommon(s)) return false;
        if (EstimateWords(s) >= MinWords) return true;
        return EstimateEntropyBits(s) >= MinEntropyBits;
    }

    public static bool IsAcceptable(string? password) => IsAcceptableV2(password);

    /// <summary>基于估算熵映射 0–100，供 UI 强度条。</summary>
    public static int ComputeScore(string? password)
    {
        if (string.IsNullOrWhiteSpace(password))
            return 0;

        var s = password.Trim();
        if (IsCommon(s))
            return Math.Min(20, s.Length * 2);

        var words = EstimateWords(s);
        if (words >= MinWords)
        {
            // 每词约 13 bit（EFF 量级），四词约 52 → 强
            var bits = words * 13.0;
            return EntropyToScore(bits);
        }

        return EntropyToScore(EstimateEntropyBits(s));
    }

    public static StrengthLevel GetLevel(int score)
    {
        if (score <= 0) return StrengthLevel.None;
        if (score <= 60) return StrengthLevel.Weak;
        if (score <= 80) return StrengthLevel.Medium;
        return StrengthLevel.Strong;
    }

    public static StrengthLevel GetLevel(string? password) => GetLevel(ComputeScore(password));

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
        if (string.IsNullOrWhiteSpace(password))
        {
            errorKey = "Tool.FileVault.PasswordEmpty";
            return false;
        }

        var s = password.Trim();
        if (IsCommon(s))
        {
            errorKey = "Tool.FileVault.PasswordTooWeak";
            return false;
        }

        if (!IsAcceptableV2(s))
        {
            errorKey = EstimateWords(s) > 0 && EstimateWords(s) < MinWords
                ? "Tool.FileVault.PasswordRequirements"
                : "Tool.FileVault.PasswordTooWeak";
            return false;
        }

        return true;
    }

    public static int EstimateWords(string s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        var parts = Regex.Split(s.Trim(), @"[\s\-_]+")
            .Where(p => p.Length > 0)
            .ToArray();
        return parts.Length;
    }

    /// <summary>
    /// 估算有效熵。长度主导；常见子串 / 连续升降 / 重复只做有上限的温和扣减，
    /// 避免「尾巴加 123456」比更短口令分数还低。
    /// </summary>
    public static double EstimateEntropyBits(string s)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        var charset = EstimateCharsetSize(s);
        if (charset <= 1) return 0;

        var logC = Math.Log2(charset);
        var unique = s.Distinct().Count();
        var bits = s.Length * logC;

        // 重复字符：有效字符集塌缩
        if (unique <= 2) bits *= 0.35;
        else if (unique < s.Length / 2.0) bits *= 0.75;

        if (IsEntirelyCommonPattern(s))
            return Math.Min(bits, 10);

        // 常见子串：只扣「多算出来的那部分」的一部分，且不超过基础熵的 25%
        var commonLen = LongestCommonPatternLength(s);
        if (commonLen > 0)
        {
            // 子串按小词表选取 ≈ 12 bit，多出来的按 55% 回收（承认仍有一点贡献）
            const double patternBits = 12.0;
            var excess = Math.Max(0, commonLen * logC - patternBits);
            bits -= Math.Min(bits * 0.25, excess * 0.55);
        }

        // 连续升/降序：按最长 run 温和扣；若已被常见数字串覆盖则不再叠加重罚
        var seq = MaxSequentialRunLength(s);
        if (seq >= 3 && commonLen < seq)
            bits -= Math.Min(8.0, (seq - 2) * 1.2);

        // 同一字符连打
        var rep = MaxRunLength(s);
        if (rep >= 3)
            bits -= Math.Min(10.0, (rep - 2) * 2.0);

        return Math.Max(0, bits);
    }

    private static int EntropyToScore(double bits)
    {
        // 0–20 → 弱；20–40 → 中；≥40 → 强（>80）
        if (bits <= 0) return 0;
        if (bits < 20) return (int)Math.Round(bits / 20.0 * 60);
        if (bits < 40) return 60 + (int)Math.Round((bits - 20) / 20.0 * 20);
        var extra = Math.Min(20, (bits - 40) / 20.0 * 20);
        return Math.Clamp(81 + (int)Math.Round(extra), 81, 100);
    }

    private static int EstimateCharsetSize(string s)
    {
        var lower = false;
        var upper = false;
        var digit = false;
        var special = false;
        var other = false;
        foreach (var c in s)
        {
            if (c is >= 'a' and <= 'z') lower = true;
            else if (c is >= 'A' and <= 'Z') upper = true;
            else if (char.IsDigit(c)) digit = true;
            else if (c is ' ' or '-' or '_') special = true;
            else other = true;
        }
        var size = 0;
        if (lower) size += 26;
        if (upper) size += 26;
        if (digit) size += 10;
        if (special) size += 3;
        if (other) size += 20;
        return Math.Max(size, 1);
    }

    private static int MaxRunLength(string password)
    {
        var maxRun = 1;
        var run = 1;
        for (var i = 1; i < password.Length; i++)
        {
            if (password[i] == password[i - 1])
            {
                run++;
                if (run > maxRun) maxRun = run;
            }
            else run = 1;
        }
        return maxRun;
    }

    private static int MaxSequentialRunLength(string password)
    {
        if (password.Length < 2) return password.Length;
        var maxRun = 1;
        var asc = 1;
        var desc = 1;
        for (var i = 1; i < password.Length; i++)
        {
            var prev = char.ToLowerInvariant(password[i - 1]);
            var cur = char.ToLowerInvariant(password[i]);
            if (cur == prev + 1)
            {
                asc++;
                desc = 1;
            }
            else if (cur == prev - 1)
            {
                desc++;
                asc = 1;
            }
            else
            {
                asc = 1;
                desc = 1;
            }
            maxRun = Math.Max(maxRun, Math.Max(asc, desc));
        }
        return maxRun;
    }

    private static int LongestCommonPatternLength(string password)
    {
        var lower = password.ToLowerInvariant();
        var best = 0;
        foreach (var p in CommonPatterns)
        {
            if (p.Length > best && lower.Contains(p, StringComparison.Ordinal))
                best = p.Length;
        }
        return best;
    }

    private static bool IsCommon(string s)
        => IsEntirelyCommonPattern(s) || (s.Length <= 6 && ContainsCommonPattern(s));

    private static bool ContainsCommonPattern(string password)
        => LongestCommonPatternLength(password) > 0;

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
