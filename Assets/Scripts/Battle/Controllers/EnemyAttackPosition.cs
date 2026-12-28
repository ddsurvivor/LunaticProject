using System.Collections.Generic;
using UnityEngine;

/// <summary>以正式范围查询评分 AOE 落点，不移动棋子、不触发命中或高亮。</summary>
public static class EnemyAttackPosition
{
    public static bool IsAOE(SkillPack skill) => skill != null &&
        (skill.target == SkillTarget.EnemyAll || skill.target == SkillTarget.All);

    /// <summary>全阵营范围攻击即使关闭多目标优化，也要为当前目标寻找安全落点。</summary>
    public static bool NeedsAim(EnemyController caster, SkillPack skill) =>
        IsAOE(skill) && (caster.maximizeAOETargets || skill.target == SkillTarget.All);

    /// <summary>仅自爆无人机的自爆攻击可以主动波及自身或友军。</summary>
    internal static bool IsDroneExplosion(EnemyController caster, SkillPack skill) =>
        caster.pieceID == 1011 && skill.additionalEffects?.Exists(effect => effect is SelfExplosionEffect) == true;

    /// <summary>查找可命中敌对目标的落点，普通攻击和技能排除误伤。</summary>
    public static bool TryFind(EnemyController caster, PieceController preferredTarget, SkillPack skill,
        out Vector3 position)
    {
        position = caster != null ? caster.transform.position : Vector3.zero;
        if (caster == null || caster.isDead || !IsAOE(skill)) return false;
        var players = BattleScene.Ins?.BM?.PlayerController?.pieces;
        if (players == null) return false;
        Vector3 origin = caster.transform.position;
        var targets = new List<PieceController>();
        var samples = new List<Vector3>();
        if (preferredTarget != null) samples.Add(preferredTarget.transform.position);
        Vector3 sum = Vector3.zero;
        foreach (var target in players)
        {
            if (!caster.maximizeAOETargets && target != preferredTarget) continue;
            if (!SkillTargeting.IsValid(caster, target, skill)) continue;
            targets.Add(target);
            samples.Add(target.transform.position);
            sum += target.transform.position;
        }
        if (targets.Count == 0) return false;
        samples.Add(sum / targets.Count);
        for (int i = 0; i < targets.Count; i++)
            for (int j = i + 1; j < targets.Count; j++)
            {
                Vector3 a = targets[i].transform.position, b = targets[j].transform.position;
                samples.Add((a + b) * 0.5f);
                // 圆形爆炸的两目标覆盖圆交点，可找到兼顾第三个目标的偏移落点。
                if (skill.rangeType == RangeType.Grenade || skill.rangeType == RangeType.Circle)
                {
                    float radius = skill.rangeType == RangeType.Grenade ? skill.explodeRadius : SkillTargeting.SingleTargetRadius;
                    Vector3 delta = b - a;
                    delta.y = 0;
                    float distance = delta.magnitude;
                    if (distance <= 0.001f || distance > 2f * radius) continue;
                    float offset = Mathf.Sqrt(Mathf.Max(0f, radius * radius - distance * distance / 4f));
                    Vector3 side = Vector3.Cross(Vector3.up, delta.normalized) * offset;
                    samples.Add((a + b) * 0.5f + side);
                    samples.Add((a + b) * 0.5f - side);
                }
            }
        if (skill.rangeType == RangeType.Fan || skill.rangeType == RangeType.Arc)
        {
            // 扇形/弧形还采样朝向，允许技能朝向落在两个棋子之间。
            for (int i = 0; i < 72; i++)
            {
                float angle = i * 5f * Mathf.Deg2Rad;
                samples.Add(origin + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * skill.rangeValue);
            }
        }
        bool selfDestruct = IsDroneExplosion(caster, skill);
        int bestCount = 0;
        bool bestIncludesPreferred = false;
        Vector3 bestAim = origin;
        void Consider(Vector3 sample)
        {
            Vector3 aim = BattleRangeRules.ClampPosition(caster, skill, sample);
            int count = 0;
            bool includesPreferred = false;
            foreach (var hit in SkillTargeting.Query(caster, skill, aim))
            {
                if (!BattleRelations.CanAttack(caster, hit))
                {
                    // 自爆允许波及友军，但不能仅为命中友军而发动。
                    if (selfDestruct) continue;
                    return;
                }
                count++;
                if (hit == preferredTarget) includesPreferred = true;
            }
            if (!caster.maximizeAOETargets && !includesPreferred) return;
            if (count == 0 || count < bestCount ||
                count == bestCount && (bestIncludesPreferred || !includesPreferred)) return;
            bestCount = count;
            bestIncludesPreferred = includesPreferred;
            bestAim = aim;
        }

        foreach (var sample in samples)
        {
            Consider(sample);
            if (skill.rangeType == RangeType.Nova || bestCount == targets.Count) break;
        }

        // 将爆心向目标外侧偏移，让目标留在爆炸边缘。最终仍按实际碰撞体判定。
        if (skill.target == SkillTarget.All && bestCount < targets.Count &&
            (skill.rangeType == RangeType.Grenade || skill.rangeType == RangeType.Circle))
        {
            bool grenade = skill.rangeType == RangeType.Grenade;
            float radius = grenade ? skill.explodeRadius : SkillTargeting.SingleTargetRadius;
            int directions = grenade ? 16 : 8;
            foreach (var target in targets)
            {
                if (!grenade && !BattleRangeRules.CanReach(caster, skill, origin, target)) continue;
                Vector3 center = target.transform.position;
                Vector3 away = center - origin;
                away.y = 0f;
                away = away.sqrMagnitude > 0.001f ? away.normalized : Vector3.forward;
                for (int i = 0; i < directions && bestCount < targets.Count; i++)
                {
                    Vector3 direction = Quaternion.AngleAxis(i * 360f / directions, Vector3.up) * away;
                    // 爆炸边缘只需覆盖实体，无需覆盖脚底中心，贴身投掷时为施放者留出间隙。
                    float width = Mathf.Max(0f, radius - BattleRangeRules.BodyDistance(center + direction * radius, target));
                    Consider(center + direction * (radius + width) * 0.95f);
                    if (grenade && bestCount < targets.Count) Consider(center + direction * radius * 0.75f);
                }
            }
        }
        position = bestAim;
        return bestCount > 0;
    }
}
