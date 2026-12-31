using UnityEngine;

/// <summary>战斗选点、射程、层高和直击遮挡共用规则。</summary>
public static class BattleRangeRules
{
    public const float SameLayerTolerance = 0.1f; // 沿用既有 layerSkill 同层判定。

    /// <summary>显式远近程标记优先；旧技能按普攻引用、敌人用途和相对近战射程兼容识别。</summary>
    public static bool IsRanged(PieceController caster, SkillPack skill)
    {
        if (caster == null || skill == null || !BattleRelations.IsOffensive(skill) ||
            skill.target is SkillTarget.Self or SkillTarget.Ally or SkillTarget.AllyBody) return false;
        if (skill.reachKind != SkillReachKind.Auto) return skill.reachKind == SkillReachKind.Ranged;
        if (SameSkill(skill, caster.pieceData?.MeleeAttack)) return false;
        if (SameSkill(skill, caster.pieceData?.RangedAttack)) return true;
        if (skill.enemySkillRole != EnemySkillRole.Auto) return skill.enemySkillRole == EnemySkillRole.RangedAttack;
        return skill.rangeValue > (caster.pieceData?.MeleeAttack?.rangeValue ?? 0f);
    }

    private static bool SameSkill(SkillPack a, SkillPack b) => b != null &&
        (ReferenceEquals(a, b) || !string.IsNullOrEmpty(a.skillId) && a.skillId == b.skillId);

    /// <summary>战斗施放距离按水平面测量，高度另由高打低和 layerSkill 规则处理。</summary>
    public static float Distance(Vector3 a, Vector3 b)
    {
        Vector3 delta = b - a;
        delta.y = 0f;
        return delta.magnitude;
    }

    /// <summary>仅高打低的远程定点施放距离使用全局倍率；自身范围、扇形和弧形的尺寸保持原配置。</summary>
    public static float CastRange(PieceController caster, SkillPack skill, Vector3 targetPosition,
        Vector3? originOverride = null)
    {
        if (skill == null) return 0f;
        float range = Mathf.Max(0f, skill.rangeValue);
        if (caster == null || skill.IsOrbitalStrike || skill.layerSkill || !IsRanged(caster, skill) ||
            skill.rangeType != RangeType.Circle && skill.rangeType != RangeType.Grenade) return range;
        var origin = originOverride ?? caster.transform.position;
        var rules = GM.Ins.DM.gameConstSO;
        return origin.y - targetPosition.y + 0.00001f >= rules.HighGroundHeightThreshold
            ? range * rules.HighGroundRangeMultiplier : range;
    }

    /// <summary>定点爆炸只检查施法者到爆心的一段，爆心到受击者之间允许有遮挡。</summary>
    public static bool IsBlastPoint(SkillPack skill) => skill.rangeType == RangeType.Grenade &&
        skill.target is SkillTarget.EnemyAll or SkillTarget.All or SkillTarget.Area;

    /// <summary>检查实际或预计出手位置到直击目标或爆心的通路，不限制支援和原地爆炸的扩散。</summary>
    public static bool HasClearShot(PieceController caster, SkillPack skill, Vector3 origin, Vector3 destination)
    {
        if (caster == null || skill == null) return false;
        // 舰炮从上方打击露天落点。确认后呼叫者换层或移到掩体后不改变落点。
        if (skill.IsOrbitalStrike) return BattleScene.Ins?.BM?.OrbitalSupport?.CanStrike(destination) == true;
        if (!BattleRelations.IsOffensive(skill) || skill.target is SkillTarget.Self or SkillTarget.Ally or SkillTarget.AllyBody ||
            skill.rangeType == RangeType.Nova || skill.AllowDeadCaster) return true;
        // 无人机的接触攻击附带自毁，仍要先能碰到目标。自毁后的爆炸按自身范围结算。
        return !BattleCoverQuery.IsBlocked(origin, destination);
    }

    /// <summary>共用水平距离、同层限制和攻击线检查；范围攻击的受击者仍由正式形状查询决定。</summary>
    public static bool CanReach(PieceController caster, SkillPack skill, Vector3 origin, Vector3 target)
    {
        if (caster == null || skill == null ||
            skill.layerSkill && Mathf.Abs(origin.y - target.y) > SameLayerTolerance) return false;
        Vector3 direction = target - origin;
        direction.y = 0f;
        float range = CastRange(caster, skill, target, origin);
        return direction.sqrMagnitude <= range * range + 0.00001f &&
            (skill.rangeType != RangeType.Fan || direction.sqrMagnitude >= 1f) &&
            HasClearShot(caster, skill, origin, target);
    }

    /// <summary>单体近战以目标有效实体碰撞体的水平最近点判定；远程、范围形状及层高规则沿用原判定。</summary>
    public static bool CanReach(PieceController caster, SkillPack skill, Vector3 origin, PieceController target,
        Vector3? targetPositionOverride = null)
    {
        Vector3 position = targetPositionOverride ?? (target != null ? target.transform.position : default);
        if (caster == null || skill == null || target == null ||
            skill.layerSkill && Mathf.Abs(origin.y - position.y) > SameLayerTolerance) return false;
        if (skill.rangeType != RangeType.Circle || !BattleRelations.IsOffensive(skill) || IsRanged(caster, skill))
            return CanReach(caster, skill, origin, position);
        float range = CastRange(caster, skill, position, origin);
        return BodyDistance(origin, target, targetPositionOverride) <= range + 0.00001f &&
            HasClearShot(caster, skill, origin, position);
    }

    /// <summary>测量目标有效实体的水平最近距离；无实体碰撞体时退回根节点距离，预览可指定平移后的位置。</summary>
    public static float BodyDistance(Vector3 origin, PieceController target, Vector3? targetPositionOverride = null)
    {
        if (target == null) return float.PositiveInfinity;
        Vector3 position = targetPositionOverride ?? target.transform.position;
        Vector3 offset = position - target.transform.position; // 移动预览平移碰撞体的查询坐标，不移动实际对象。
        float distance = float.PositiveInfinity;
        foreach (var body in target.GetComponentsInChildren<Collider>())
        {
            if (!body.enabled || body.isTrigger || !body.gameObject.activeInHierarchy ||
                body.GetComponentInParent<PieceController>() != target) continue;
            // 战斗射程只量水平距离，在实体中部取最近点，避免脚底的胶囊圆端缩短可攻击体积。
            Vector3 probe = origin - offset;
            probe.y = body.bounds.center.y;
            distance = Mathf.Min(distance, Distance(origin, body.ClosestPoint(probe) + offset));
        }
        return float.IsPositiveInfinity(distance) ? Distance(origin, position) : distance;
    }

    /// <summary>保留可跨层技能的目标高度，只限制水平施放距离；支援与近战不获得高打低加成。</summary>
    public static Vector3 ClampPosition(PieceController caster, SkillPack skill, Vector3 position)
    {
        // 禁区或射程外的轨道落点不能吸附到另一个合法爆心。
        if (skill.IsOrbitalStrike) return position;
        var origin = caster.transform.position;
        var result = SkillTargeting.ClampPosition(origin, position, CastRange(caster, skill, position));
        if (!skill.layerSkill) result.y = position.y;
        return result;
    }
}
