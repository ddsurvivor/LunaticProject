using System;
using UnityEngine;

/// <summary>
/// buff管理器
/// 负责添加、移除buff，每回合结算buff效果
/// </summary>
public class BuffManager : MonoBehaviour
{
    [Min(1)] public int defaultBarrierHealth = 100;
    [Min(1)] public int defaultRetaliationTurns = 3;

    [Header("状态数值（开战前配置，百分比填整数）")]
    [Range(0, 100)] public int chargeBonus = 30;
    [Range(0, 100)] public int shieldReduction = 30;
    [Range(0, 100)] public int disruptPenalty = 30;
    [Range(0, 100)] public int overloadPenalty = 50;
    [Range(0, 99)] public int moveSlowPercent = 50; // 只降低导航速度，避免零速阻塞。
    [Range(0, 100)] public int concealBonus = 30;
    [Range(0, 100)] public int frailArmorPenalty = 30;
    [Range(0, 100)] public int frailDamagePenalty = 20;
    [Range(0, 100)] public int autoHealPercent = 15;
    [Range(0, 100)] public int retaliationDamagePercent = 20;
    [Range(0, 100)] public int actionDamagePercent = 15;
    [Range(0, 100)] public int actionDebuffChance = 30;
    [Min(1)] public int burnDecay = 3;

    private static int PercentOfHealth(UnitAttrCenter unit, int percent) =>
        (int)(((long)unit.MaxHealth * Mathf.Clamp(percent, 0, 100) + 99) / 100);

    public static bool CanTarget(PieceController attacker, PieceController target)
    {
        return attacker != null && target != null && (!BattleRelations.CanAttack(attacker, target) ||
            target.unitAttrCenter.GetBuffStacks(BuffType.CognitiveProtection) == 0);
    }

    // 每次攻击每个目标触发一次，未命中也会招致反噬。
    public void OnAttacked(PieceController attacker, PieceController target)
    {
        if (!BattleRelations.CanAttack(attacker, target)) return;
        var protection = target.unitAttrCenter.buffStates.Find(
            b => b.buffType == BuffType.OffensiveCognitiveProtection);
        if (protection == null || attacker.isDead) return;
        int turns = Mathf.Max(1, protection.retaliationTurns);
        ApplyState(attacker.unitAttrCenter, BuffType.MemeticRetaliation, turns, 0, 0,
            target, null, "进攻性认知防护", BuffStackMode.Refresh, 0);
    }

    // 破盾的这一段攻击仍被完全吸收，不将溢出伤害传给生命值。
    public int AbsorbAttack(UnitAttrCenter unit, int damage)
    {
        var barrier = unit.buffStates.Find(b => b.buffType == BuffType.SlowingField);
        if (barrier == null) return damage;
        barrier.barrierHealth -= Mathf.Max(0, damage);
        if (barrier.barrierHealth <= 0) RemoveBuff(unit, BuffType.SlowingField, -1);
        else RefreshEnemyBuffs(unit);
        return 0;
    }

    public bool OnAction(UnitAttrCenter unit)
    {
        if (unit.pc.isDead || unit.GetBuffStacks(BuffType.Stun) != 0) return false;
        if (unit.GetBuffStacks(BuffType.SpontaneousMemeticAttack) != 0)
        {
            unit.TakeDamage(new AttackPack(PercentOfHealth(unit, actionDamagePercent), DamageType.Electric),
                new BattleDamageSource(BattleDamageKind.ActionEffect, unit.pc));
            if (unit.pc.isDead) return false;
            if (BattleRandom.Range(0, 100) < actionDebuffChance)
            {
                BuffType[] states = { BuffType.Disrupt, BuffType.Bind, BuffType.Stun };
                AddBuff(unit, states[BattleRandom.Range(0, states.Length)], caster: unit.pc, source: "自发模因攻击");
            }
        }
        return !unit.pc.isDead && unit.GetBuffStacks(BuffType.Stun) == 0;
    }

    internal static bool MatchesTarget(SkillTarget filter, PieceController actor, PieceController target) =>
        filter switch
        {
            SkillTarget.All => true,
            SkillTarget.Ally or SkillTarget.AllyBody => BattleRelations.CanSupport(actor, target),
            SkillTarget.Enemy or SkillTarget.EnemyAll or SkillTarget.FarthestEnemy => BattleRelations.CanAttack(actor, target),
            _ => false
        };

    /// <summary>对已筛选的单个目标执行技能状态条目，每个条目仅判定一次配置概率。</summary>
    public void ResolvePack(UnitAttrCenter unit, BuffPack pack, PieceController caster, SkillPack skill)
    {
        if (unit == null || unit.pc == null || unit.pc.isDead || pack == null ||
            pack.ValidationError() != null || !GameConst.CheckRate(pack.rate)) return;
        if (pack.operation != BuffOperation.Apply)
        {
            Dispel(unit, pack.operation, pack.buffType);
            return;
        }
        ApplyState(unit, pack.buffType, pack.stacks, pack.barrierHealth, pack.retaliationTurns,
            caster, skill, null, pack.stackMode, pack.maxStacks);
    }

    /// <summary>清除匹配的普通状态和永久技能层，保留独立环境来源及强制停机。</summary>
    public void Dispel(UnitAttrCenter unit, BuffOperation operation, BuffType specific = default)
    {
        if (unit == null) return;
        foreach (var state in unit.buffStates.ToArray())
        {
            bool matches = operation switch
            {
                BuffOperation.CleanseDebuffs => (int)state.buffType >= 100,
                BuffOperation.DispelBuffs => (int)state.buffType < 100,
                BuffOperation.RemoveSpecific => state.buffType == specific,
                _ => false
            };
            if (!matches || state.stacks == 0) continue;
            if (state.buffType == BuffType.Stun && unit.pc.GetComponent<BarrierEmitter>()?.ShutdownTurns > 0) continue;
            RemoveBuff(unit, state.buffType, -1);
        }
    }

    /// <summary>非技能入口按原有规则延长层数，技能或被动可显式传入来源。</summary>
    public void AddBuff(UnitAttrCenter unit, BuffType buff, int stack = 1, int barrierHealth = 0,
        int retaliationTurns = 0, PieceController caster = null, SkillPack skill = null, string source = null)
    {
        ApplyState(unit, buff, stack, barrierHealth, retaliationTurns, caster, skill, source, BuffStackMode.Extend, 0);
    }

    /// <summary>破盾停机属于装置规则，不能被普通异常抗性阻止。</summary>
    public void ApplyShutdown(UnitAttrCenter unit) =>
        ApplyState(unit, BuffType.Stun, 2, 0, 0, unit.pc, null, "破盾停机", BuffStackMode.Extend, 0, true);

    private void ApplyState(UnitAttrCenter unit, BuffType buff, int stack, int barrierHealth, int retaliationTurns,
        PieceController caster, SkillPack skill, string source, BuffStackMode mode, int limit, bool forced = false)
    {
        if (unit == null || unit.pc == null || unit.pc.isDead || stack == 0 || stack < -1 ||
            !Enum.IsDefined(typeof(BuffType), buff)) return;
        // 默认零抗性不消耗随机序列。免疫只阻止新施加，不撤销已有状态。
        var data = unit.pc.pieceData;
        if (!forced && data != null && (data.buffImmunities?.Contains(buff) == true ||
            (int)buff >= 100 && data.debuffResistance > 0 && GameConst.CheckRate(data.debuffResistance))) return;
        BattleScene.Ins.BM.ClearMoveUndo();
        var state = unit.buffStates.Find(b => b.buffType == buff);
        int previous = state?.intensity ?? 0;
        if (state == null)
        {
            state = new BuffState(buff, 0);
            unit.buffStates.Add(state);
        }

        // 强化共用一份持续时间。其他来源的较低上限不能截短已有状态。
        int old = state.stacks;
        if (mode == BuffStackMode.Intensify && old != 0 && state.intensity < limit) state.intensity++;
        if (old == -1 || stack == -1) state.stacks = -1;
        else
        {
            int duration = mode == BuffStackMode.Extend ? SaturatingAdd(old, stack) : Mathf.Max(old, stack);
            state.stacks = mode != BuffStackMode.Intensify && limit > 0
                ? Mathf.Max(old, Mathf.Min(duration, limit)) : duration;
        }
        if (mode != BuffStackMode.Extend && state.stacks > 0 && stack >= old)
            state.durationPending = false; // 回合内刷新后，从下次自身回合开始计时。
        if (state.intensity != previous) ApplyMagnitude(buff, unit, state.intensity - previous);
        state.caster = caster;
        state.sourceName = caster == null ? source : caster.pieceData?.pieceName ?? caster.name;
        state.skillId = skill?.skillId;
        state.skillName = skill?.skillName ?? (caster != null ? source : null);
        if (buff == BuffType.SlowingField)
        {
            state.stacks = -1;
            state.barrierHealth = SaturatingAdd(state.barrierHealth, Mathf.Max(1, barrierHealth > 0 ? barrierHealth : defaultBarrierHealth));
        }
        if (buff == BuffType.OffensiveCognitiveProtection)
            state.retaliationTurns = Mathf.Max(1, retaliationTurns > 0 ? retaliationTurns : defaultRetaliationTurns);
        if (buff == BuffType.Stun) unit.SetMovePoint(0);
        int added = state.stacks > 0 ? state.stacks - old : 0;
        BattleScene.Ins.BM.tipTextManager.ShowBuffAdded(unit.transform, buff.ToChinese(), added);
        RefreshEnemyBuffs(unit);
    }

    private static int SaturatingAdd(int a, int b) => (int)Math.Min(int.MaxValue, (long)a + b);

    // 移除buff
    public void RemoveBuff(UnitAttrCenter unit, BuffType buff, int stack = 1)
    {
        if (unit == null || stack == 0 || stack < -1) return;
        var existingBuff = unit.buffStates.Find(b => b.buffType == buff);
        if (existingBuff != null)
        {
            if (existingBuff.stacks == -1 && stack != -1) // 无限层数
            {
                return;
            }


            BattleScene.Ins.BM.ClearMoveUndo();
            existingBuff.stacks = stack == -1 ? 0 : Mathf.Max(0, existingBuff.stacks - stack);
            if (existingBuff.stacks == 0 && existingBuff.sources.Count == 0)
            {
                unit.buffStates.Remove(existingBuff);
                ApplyMagnitude(buff, unit, -existingBuff.intensity);
            }
            else if (existingBuff.stacks == 0)
            {
                // 仅余掩体来源时恢复基础倍率，移除已失效的技能归属。
                ApplyMagnitude(buff, unit, 1 - existingBuff.intensity);
                existingBuff.intensity = 1;
                existingBuff.caster = null;
                existingBuff.sourceName = existingBuff.skillId = existingBuff.skillName = null;
            }
            RefreshEnemyBuffs(unit);
        }
    }

    // 掩体等来源独立持有状态，离开来源时保留技能施加的持续层数。
    public void AddBuffSource(UnitAttrCenter unit, BuffType buff, object source)
    {
        if (unit == null || unit.pc == null || source == null || unit.pc.isDead ||
            !Enum.IsDefined(typeof(BuffType), buff)) return;
        var state = unit.buffStates.Find(b => b.buffType == buff);
        if (state == null)
        {
            state = new BuffState(buff, 0);
            unit.buffStates.Add(state);
            ApplyBuff(buff, unit);
        }
        if (state.sources.Add(source)) BattleScene.Ins.BM.ClearMoveUndo();
        RefreshEnemyBuffs(unit);
    }

    public void RemoveBuffSource(UnitAttrCenter unit, BuffType buff, object source)
    {
        var state = unit?.buffStates.Find(b => b.buffType == buff);
        if (state == null || !state.sources.Remove(source)) return;
        BattleScene.Ins.BM.ClearMoveUndo();
        if (state.stacks == 0) RemoveBuff(unit, buff, -1);
        RefreshEnemyBuffs(unit);
    }

    private static void RefreshEnemyBuffs(UnitAttrCenter unit)
    {
        if (unit.pc is EnemyController enemy && enemy.enemyCanvas != null)
            enemy.enemyCanvas.UpdateBuffs(unit.buffStates);
    }

    /// <summary>仅增减一份基础属性，不改变状态列表。</summary>
    public void ApplyBuff(BuffType buff, UnitAttrCenter unit, bool add = true) =>
        ApplyMagnitude(buff, unit, add ? 1 : -1);

    private void ApplyMagnitude(BuffType buff, UnitAttrCenter unit, float value)
    {
        switch (buff)
        {
            case BuffType.Charge:
                unit.AddBuffAttr(BuffAttrType.DamageIncrease, value * chargeBonus);
                break;
            case BuffType.Shield:
                unit.AddBuffAttr(BuffAttrType.DamageReduction, value * shieldReduction);
                break;
            case BuffType.Disrupt:
                unit.AddBuffAttr(BuffAttrType.HitRate, value * -disruptPenalty);
                break;
            case BuffType.Overload:
                unit.AddBuffAttr(BuffAttrType.MoveRangePercent, value * -overloadPenalty);
                break;
            case BuffType.Bind:
                // 移动范围减少100%
                unit.AddBuffAttr(BuffAttrType.MoveRangePercent, value * -100);
                break;
            case BuffType.Conceal:
                unit.AddBuffAttr(BuffAttrType.EvasionRate, value * concealBonus);
                break;
            case BuffType.Frail:
                unit.AddBuffAttr(BuffAttrType.MeleeArmorPercent, value * -frailArmorPenalty);
                unit.AddBuffAttr(BuffAttrType.DamageIncrease, value * -frailDamagePenalty);
                break;
            default:
                break;
        }
    }


    // 回合开始结算持续伤害/治疗，普通持续状态保留到本回合结束。
    public void ProcessBuffs(UnitAttrCenter unit)
    {
        var snapshot = unit.buffStates.ToArray();
        for (var i = snapshot.Length - 1; i >= 0; i--)
        {
            if (unit.pc.isDead) break;
            var buff = snapshot[i];
            if (!unit.buffStates.Contains(buff)) continue;
            buff.durationPending = buff.stacks > 0 && buff.buffType != BuffType.Burn &&
                buff.buffType != BuffType.SlowingField;
            switch (buff.buffType)
            {
                case BuffType.SlowingField:
                    continue;
                case BuffType.Stun:
                    unit.SetMovePoint(0);
                    break;
                case BuffType.MemeticRetaliation:
                    unit.TakeDamage(new AttackPack(PercentOfHealth(unit, retaliationDamagePercent), DamageType.Electric),
                        new BattleDamageSource(BattleDamageKind.Periodic));
                    break;
                case BuffType.AutoHeal:
                    int healAmount = PercentOfHealth(unit, autoHealPercent);
                    unit.Heal(healAmount);
                    break;
                case BuffType.Burn:
                    // 持续掉血
                    int burnDamage = Mathf.Max(1, unit.GetBuffStacks(BuffType.Burn));
                    unit.TakeDamage(new AttackPack(burnDamage, DamageType.Electric),
                        new BattleDamageSource(BattleDamageKind.Periodic));
                    RemoveBuff(unit, BuffType.Burn, Mathf.Max(1, burnDecay));
                    continue;
                default:
                    break;
            }

        }
    }

    public void ProcessBuffDurations(UnitAttrCenter unit)
    {
        foreach (var buff in unit.buffStates.ToArray())
        {
            if (!buff.durationPending) continue;
            buff.durationPending = false;
            RemoveBuff(unit, buff.buffType);
        }
    }
}
