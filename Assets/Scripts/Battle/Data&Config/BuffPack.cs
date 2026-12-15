using System;
using UnityEngine;

public enum BuffOperation { Apply, CleanseDebuffs, DispelBuffs, RemoveSpecific }
public enum BuffStackMode { Extend, Refresh, Intensify }

[Serializable]
public class BuffPack
{
    public BuffType buffType;
    public int stacks;
    [Range(0, 100)] public int rate;
    public SkillTarget target;
    [Min(0)] public int barrierHealth; // 0 使用管理器默认耐久。
    [Min(0)] public int retaliationTurns; // 0 使用管理器默认反噬回合。
    public BuffOperation operation;
    public BuffStackMode stackMode;
    [Min(0)] public int maxStacks; // 延长、刷新时限制持续层数，强化时限制强度。

    /// <summary>技能表和运行时共用校验，返回首个错误，合法时返回空值。</summary>
    public string ValidationError()
    {
        if (!Enum.IsDefined(typeof(BuffOperation), operation)) return "未知状态操作";
        if (!Enum.IsDefined(typeof(SkillTarget), target) || target == SkillTarget.Area) return "请选择实际受益或受击目标";
        if (rate < 0 || rate > 100) return "概率应在 0 到 100 之间";
        if (operation == BuffOperation.CleanseDebuffs || operation == BuffOperation.DispelBuffs) return null;
        if (!Enum.IsDefined(typeof(BuffType), buffType)) return "未指定有效状态";
        if (operation == BuffOperation.RemoveSpecific) return null;
        if (stacks == 0 || stacks < -1) return "层数应为正数或 -1";
        if (barrierHealth < 0 || retaliationTurns < 0 || maxStacks < 0) return "耐久、反噬回合和上限不能为负";
        if (!Enum.IsDefined(typeof(BuffStackMode), stackMode)) return "未知叠加模式";
        if (buffType == BuffType.SlowingField && (maxStacks != 0 || stackMode != BuffStackMode.Extend))
            return "阻速场仅累加耐久";
        if (stackMode == BuffStackMode.Intensify)
        {
            if (maxStacks < 1) return "强化必须设置强度上限";
            if (buffType is not (BuffType.Charge or BuffType.Shield or BuffType.Conceal or
                BuffType.Disrupt or BuffType.Overload or BuffType.Frail)) return "该状态不支持数值强化";
        }
        return null;
    }
}
