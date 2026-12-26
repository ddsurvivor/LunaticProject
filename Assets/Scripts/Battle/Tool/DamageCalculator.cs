using System;

/// <summary>暗骰伤害规则；实战和预览共用确定性计算入口。</summary>
public static class DamageCalculator
{
    public const int MinDice = 4;
    public const int MaxDice = 24;
    private const int ArmorBypassThreshold = 18; // 每段非显式暴击伤害约有 20% 的概率无视护甲。

    /// <summary>返回伤害判定用的 4D6 点数，边界点数用同一组骰子判定大成功。</summary>
    public static int Roll4D6()
    {
        int firstPair = BattleRandom.Range(1, 7) + BattleRandom.Range(1, 7);
        int secondPair = BattleRandom.Range(1, 7) + BattleRandom.Range(1, 7);
        int total = firstPair + secondPair;

        // 18 点以上有 206 种组合。17 点时两对必不相等，按大小平分 104 种组合，共 258/1296。
        return total == ArmorBypassThreshold - 1 && firstPair > secondPair ? ArmorBypassThreshold : total;
    }

    public static int CalculateActualDamage(int atk, int def, bool isCrit, int critMultiplierPct)
    {
        return CalculateDamage(atk, def, isCrit, critMultiplierPct, isCrit ? MinDice : Roll4D6());
    }

    /// <summary>用实战掷出的判定点数或预览枚举值结算单段伤害，不消耗随机数。</summary>
    public static int CalculateDamage(int atk, int def, bool isCrit, int critMultiplierPct, int dice)
    {
        // 显式暴击与暗骰大成功共用倍率，攻防差只影响其余判定。
        if (critMultiplierPct == 0) critMultiplierPct = 100;
        if (isCrit || dice >= ArmorBypassThreshold) return (int)Math.Floor(atk * (critMultiplierPct / 100f));

        // 检定失败造成 20% 伤害，普通成功扣除护甲。
        int check = atk + dice - def;
        if (check < 6) return (int)Math.Floor(atk * 0.2f);
        return Math.Max(0, atk - def);
    }

    public static DamagePreviewResult CalculateDamagePreview(int atk, int def,
        bool isCrit = false, int critMultiplierPct = 100)
    {
        // 3. 遍历所有可能点数；失败伤害可能高于普通成功，不能只取端点。
        int min = int.MaxValue;
        int max = int.MinValue;
        for (int dice = MinDice; dice <= MaxDice; dice++)
        {
            int damage = CalculateDamage(atk, def, isCrit, critMultiplierPct, dice);
            min = Math.Min(min, damage);
            max = Math.Max(max, damage);
        }
        return DamagePreviewResult.Create(min, max);
    }
}

public struct DamagePreviewResult
{
    public int MinDamage { get; set; }
    public int MaxDamage { get; set; }
    public int YellowZoneValue { get; set; }
    public int RedZoneValue { get; set; }

    public static DamagePreviewResult Create(int min, int max)
    {
        return new DamagePreviewResult
        {
            MinDamage = min, MaxDamage = max, YellowZoneValue = min, RedZoneValue = max
        };
    }
}
