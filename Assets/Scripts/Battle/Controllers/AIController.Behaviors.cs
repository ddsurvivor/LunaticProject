using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

public partial class AIController
{
    private readonly HashSet<EnemyController> woundedAttackDone = new(); // 残血应对期间每个个人回合最多主动攻击一次。
    private readonly HashSet<EnemyController> healedThisTurn = new(); // 避免延迟治疗在同一回合重复施放。

    private bool TryDesignAttack(EnemyController piece, PieceController target, EnemyStrategy strategy, bool allowMove)
    {
        var mode = strategy.Action;
        float distance = BattleRangeRules.Distance(piece.transform.position, target.transform.position);
        bool far = distance > EnemyBehaviorRules.MaximumRange(piece, target.transform.position) * 0.5f;
        if (mode == EnemyAIType.WeakestDefenseShooter && allowMove && retreatAfterShot.Remove(piece) && TryShooterEvade(piece)) return true;
        if (TryCreateExplosivePlan(piece, out var explosive) && TryAttackPlan(piece, explosive, false)) return true;
        if (allowMove && (piece.navigate || piece.CanFlyBetweenFloors) && Mathf.Abs(target.transform.position.y - piece.transform.position.y) > 1f &&
            !CanUseCurrentLayerAttack(piece, target))
            return TryPursueAcrossFloors(piece, target.transform.position);

        if (mode == EnemyAIType.WeakestDefenseShooter)
        {
            if (TryAttackPlan(piece, NormalPlan(piece, target, true), false) || actionAttempted) return true;
            // 隔墙时优先找能开火的位置，避免把墙另一侧的近距离目标当成必须后撤的威胁。
            if (allowMove && BattleRangeRules.HasClearShot(piece, piece.pieceData.RangedAttack,
                piece.transform.position, target.transform.position) && TryShooterEvade(piece)) return true;
            if (!allowMove) return false;
            return TryAttackPlan(piece, NormalPlan(piece, target, true)) || actionAttempted ||
                TryApproachForAttack(piece, target, piece.pieceData.RangedAttack);
        }

        bool crowd = (mode == EnemyAIType.DamageHunterAOE || mode == EnemyAIType.DamageHunterRangedSkill) && HasMultiTargetAttack(piece, target);
        bool lowTarget = mode == EnemyAIType.DamageHunterRangedSkill && decisionSkills.Count > 0 &&
            BattleScene.Ins.BM.PlayerController.pieces.Any(p => IsValidTarget(piece, p) &&
            EnemyBehaviorRules.BelowHealth(p, piece.executeHealthRatio) &&
            decisionSkills.Any(s => IsOffensiveSkill(s) && CanExecuteAttack(piece, p, s)));
        if (mode == EnemyAIType.DamageHunterAOE && crowd && TryModeSkill(piece, target, null, true, allowMove)) return true;
        if (mode == EnemyAIType.DamageHunterRangedSkill)
        {
            if ((crowd || lowTarget) && TryModeSkill(piece, lowTarget ? FindLowHealthSkillTarget(piece) ?? target : target,
                null, crowd && !lowTarget, false)) return true;
            if (far && TryModeSkill(piece, target, EnemySkillRole.RangedAttack, false, allowMove)) return true;
        }
        if (mode == EnemyAIType.DamageHunterMeleeSkill && distance < EnemyBehaviorRules.MaximumRange(piece, target.transform.position) * 0.5f &&
            TryModeSkill(piece, target, EnemySkillRole.MeleeAttack, false, allowMove)) return true;
        if ((mode == EnemyAIType.SkillUser || mode == EnemyAIType.HealingSupport) &&
            TryModeSkill(piece, target, null, false, allowMove)) return true;

        bool ranged = EnemyBehaviorRules.PreferRanged(piece, mode, distance, target.transform.position);
        if (EnemyBehaviorRules.IsMeleeOnly(mode)) ranged = false;
        if (mode == EnemyAIType.Shoot) ranged = true;
        if (mode == EnemyAIType.DamageHunterAOE && crowd)
        {
            foreach (bool useRanged in new[] { ranged, !ranged })
            {
                var plan = NormalPlan(piece, target, useRanged);
                if (EnemyAttackPosition.IsAOE(plan.Skill) && CountSkillHits(piece, target, plan.Skill) > 1 &&
                    (TryAttackPlan(piece, plan, false) || actionAttempted)) return true;
            }
        }
        if (TryAttackPlan(piece, NormalPlan(piece, target, ranged), allowMove) || actionAttempted) return true;
        if (!allowMove) return false;
        // 模式1无弹药或处于半射程内时坚持近战，不通过失败回退偷偷改成射击。
        return TryApproachForAttack(piece, target, ranged ? piece.pieceData.RangedAttack : piece.pieceData.MeleeAttack);
    }

    private bool TryModeSkill(EnemyController piece, PieceController target, EnemySkillRole? role, bool multiOnly, bool allowMove)
    {
        if (decisionSkills.Count == 0) return false;
        // 优先执行当前能命中的技能，再考虑移动后施放，避免忽略眼前可用的群攻。
        for (int pass = 0; pass < (allowMove ? 2 : 1); pass++)
            foreach (var skill in decisionSkills)
            {
                if (!IsOffensiveSkill(skill) || EnemyBehaviorRules.SkillRole(piece, skill) == EnemySkillRole.Healing ||
                    role.HasValue && EnemyBehaviorRules.SkillRole(piece, skill) != role.Value) continue;
                if (multiOnly && CountSkillHits(piece, target, skill) < 2) continue;
                if (pass == 0 && !CanExecuteAttack(piece, target, skill)) continue;
                var plan = new AttackPlan { Target = target, Skill = skill, Action = ActionType.Skill, Strategy = piece.ResolveStrategy() };
                if (TryAttackPlan(piece, plan, pass != 0) || actionAttempted) return true;
            }
        return false;
    }

    private bool HasMultiTargetAttack(EnemyController piece, PieceController target)
    {
        if (CountSkillHits(piece, target, piece.pieceData.MeleeAttack) > 1 || CountSkillHits(piece, target, piece.pieceData.RangedAttack) > 1) return true;
        return decisionSkills.Any(s => IsOffensiveSkill(s) &&
            CountSkillHits(piece, target, s) > 1);
    }

    private static int CountSkillHits(EnemyController piece, PieceController target, SkillPack skill)
    {
        if (!EnemyAttackPosition.IsAOE(skill)) return 0;
        if (!EnemyAttackPosition.NeedsAim(piece, skill)) return SkillTargeting.Query(piece, skill, target.transform.position)
            .Count(t => t.isPlayerPiece != piece.isPlayerPiece);
        return EnemyAttackPosition.TryFind(piece, target, skill, out var aim)
            ? SkillTargeting.Query(piece, skill, aim).Count(t => t.isPlayerPiece != piece.isPlayerPiece) : 0;
    }

    private PieceController FindLowHealthSkillTarget(EnemyController piece)
    {
        return BattleScene.Ins.BM.PlayerController.pieces.Where(p => IsValidTarget(piece, p) &&
            EnemyBehaviorRules.BelowHealth(p, piece.executeHealthRatio) &&
            decisionSkills.Any(s => IsOffensiveSkill(s) && CanExecuteAttack(piece, p, s)))
            .OrderBy(p => p.unitAttrCenter.CurHealth).FirstOrDefault();
    }

    private bool TryHealingPriority(EnemyController piece, EnemyStrategy strategy)
    {
        if ((!piece.prioritizeHealing && strategy.Action != EnemyAIType.HealingSupport) || healedThisTurn.Contains(piece) ||
            !CanAfford(piece, ActionType.Skill)) return false;
        if (pendingAttacks.TryGetValue(piece, out var pending) && pending.Support)
        {
            pendingAttacks.Remove(piece);
            if (IsSupportTarget(piece, pending.Target, pending.Skill) && TryAttackPlan(piece, pending)) return true;
        }
        var allies = pieces.Concat(new[] { piece }).Distinct().Where(p => p != null && !p.isDead &&
            p.gameObject.activeInHierarchy && (p == piece || p is EnemyController e && e.isActived) &&
            EnemyBehaviorRules.BelowHealth(p, piece.healHealthRatio) &&
            Vector3.Distance(piece.transform.position, p.transform.position) <= piece.unitAttrCenter.MoveRange)
            .OrderBy(p => p.unitAttrCenter.CurHealth / (float)p.unitAttrCenter.MaxHealth);
        foreach (var ally in allies)
            foreach (var skill in decisionSkills)
            {
                if (EnemyBehaviorRules.SkillRole(piece, skill) != EnemySkillRole.Healing ||
                    !IsSupportTarget(piece, ally, skill)) continue;
                // 自动治疗尚在生效时不重复覆盖，优先把回复机会让给其他伤员。
                if (skill.buffPacks != null && skill.buffPacks.Any(b => b != null && b.operation == BuffOperation.Apply && b.buffType == BuffType.AutoHeal) &&
                    ally.unitAttrCenter.GetBuffStacks(BuffType.AutoHeal) != 0) continue;
                var plan = new AttackPlan { Target = ally, Skill = skill, Action = ActionType.Skill,
                    Strategy = strategy, Support = true };
                if (TryAttackPlan(piece, plan) || actionAttempted) return true;
            }
        return false;
    }

    private const int BlackSuitId = 1005; // 方尖碑也带“黑衣人”模因标签，只按棋子编号区分。
    private const int WoundedRangedChance = 60; // 原本不优先远射时，额外改选远射的百分比。

    private static bool CanSkirmishWhenWounded(EnemyController piece, EnemyStrategy strategy) =>
        piece.pieceData?.pieceId == BlackSuitId && piece.pieceData.RangedAttack != null &&
        !EnemyBehaviorRules.IsMeleeOnly(strategy.Action);

    private static bool PreferWoundedShot(EnemyController piece, EnemyAIType mode, Vector3 target) =>
        EnemyBehaviorRules.PreferRanged(piece, mode, BattleRangeRules.Distance(piece.transform.position, target), target) ||
        BattleRandom.Range(0, 100) < WoundedRangedChance;

    private bool TryWoundedSkirmish(EnemyController piece, PieceController target, EnemyStrategy strategy)
    {
        // 续接已为射击移动或装填的计划，不重选攻击方式。
        bool committed = pendingAttacks.TryGetValue(piece, out var pending) &&
            pending.Action == ActionType.RangedAttack && pending.Explosive == null && IsValidTarget(piece, pending.Target);
        pendingAttacks.Remove(piece);
        if (committed) target = pending.Target;
        if (!IsValidTarget(piece, target)) return false;
        var shot = NormalPlan(piece, target, true);
        if (woundedAttackDone.Contains(piece)) return TryOpenShootingDistance(piece, shot, 0);

        if (!committed && strategy.Action == EnemyAIType.SkillUser && TryModeSkill(piece, target, null, false, false)) return true;
        var attr = piece.unitAttrCenter;
        bool reload = attr.AmmoCount <= 0;
        int reserve = ActionCost(ActionType.RangedAttack) + (reload ? ActionCost(ActionType.Reload) : 0);
        if (attr.CurMovePoint >= reserve && (!reload || attr.MaxAmmoCount > 0))
        {
            if (!committed && !PreferWoundedShot(piece, strategy.Action, target.transform.position) &&
                TryWoundedAttack(piece, target, strategy)) return true;

            // 首选目标受阻时，沿用残血敌人可就地换目标的规则。
            if (!CanExecutePlan(piece, shot))
            {
                foreach (var other in BattleScene.Ins.BM.PlayerController.pieces)
                {
                    if (other == target || !IsValidTarget(piece, other) || !CanExecuteAttack(piece, other, shot.Skill)) continue;
                    shot.Target = other;
                    break;
                }
            }
            if (TryOpenShootingDistance(piece, shot, reserve) || TryAttackPlan(piece, shot))
            {
                if (!piece.isDead && !woundedAttackDone.Contains(piece)) pendingAttacks[piece] = shot;
                return true;
            }
        }
        if (actionAttempted || TryWoundedAttack(piece, target, strategy)) return true;
        if (CanExecutePlan(piece, shot)) return false;
        if (Mathf.Abs(target.transform.position.y - piece.transform.position.y) > 1f &&
            TryPursueAcrossFloors(piece, target.transform.position)) return true;
        return TryApproachForAttack(piece, target, shot.Skill);
    }

    private bool TryOpenShootingDistance(EnemyController piece, AttackPlan shot, int reserve)
    {
        if (previousPositions.ContainsKey(piece) || !CanMove(piece) ||
            piece.unitAttrCenter.CurMovePoint < reserve + ActionCost(ActionType.Move)) return false;
        var origin = piece.transform.position;
        var center = shot.Target.transform.position;
        float range = BattleRangeRules.CastRange(piece, shot.Skill, center);
        var threats = BattleScene.Ins.BM.PlayerController.pieces.Where(p => IsValidTarget(piece, p)).ToList();
        if (threats.Count == 0) return false;
        float Nearest(Vector3 point) => threats.Min(p => BattleRangeRules.Distance(point, p.transform.position));
        float initial = Nearest(origin);
        if (initial >= range * 0.5f) return false;

        // 只在本层拉开一次，必须能命中目标。超过六成射程后优先短路径，不再奖励后退。
        center.y = origin.y;
        var candidates = FindPositions(piece, center, range, piece.unitAttrCenter.MoveRange,
            p => Nearest(p) > initial + MinimumMove && CanAttackFrom(piece, p, shot.Target, shot.Skill, NeedsClearShot(piece)));
        foreach (var candidate in candidates.OrderByDescending(c => Mathf.Min(Nearest(c.Position), range * 0.6f))
                     .ThenBy(c => c.PathLength))
            if (TryMoveTo(piece, candidate.Position)) return true;
        return false;
    }

    private bool TryWoundedAttack(EnemyController piece, PieceController preferred, EnemyStrategy strategy)
    {
        if (IsValidTarget(piece, preferred) && TryDesignAttack(piece, preferred, strategy, false)) return true;
        // 撤离前可攻击其他在范围内的目标，不为追逐原仇恨目标浪费逃生机会。
        foreach (var target in BattleScene.Ins.BM.PlayerController.pieces)
            if (target != preferred && IsValidTarget(piece, target) && TryDesignAttack(piece, target, strategy, false)) return true;
        return false;
    }

    private static bool IsSupportTarget(EnemyController piece, PieceController target, SkillPack skill)
    {
        if (skill == null || target == null || target.isDead || !target.gameObject.activeInHierarchy ||
            target.isPlayerPiece != piece.isPlayerPiece || !EnemyBehaviorRules.BelowHealth(target, piece.healHealthRatio)) return false;
        return skill.target == SkillTarget.Area || SkillTargeting.IsValid(piece, target, skill);
    }

    private static bool CanExecuteSupport(EnemyController piece, PieceController target, SkillPack skill)
    {
        if (!IsSupportTarget(piece, target, skill)) return false;
        if (skill.layerSkill && Mathf.Abs(piece.transform.position.y - target.transform.position.y) > 0.1f) return false;
        if (skill.target == SkillTarget.Area) return Vector3.Distance(piece.transform.position, target.transform.position) <= skill.rangeValue;
        return SkillTargeting.Query(piece, skill, target.transform.position).Contains(target);
    }

    private bool CanUseCurrentLayerAttack(EnemyController piece, PieceController target)
    {
        if (EnemyBehaviorRules.IsMeleeOnly(piece.ResolveStrategy().Action)) return false;
        if (piece.unitAttrCenter.AmmoCount > 0 && CanExecuteAttack(piece, target, piece.pieceData?.RangedAttack)) return true;
        return decisionSkills.Any(skill => IsOffensiveSkill(skill) &&
            CanExecuteAttack(piece, target, skill));
    }

    private static bool NeedsClearShot(EnemyController piece) => piece.ResolveStrategy().Action == EnemyAIType.WeakestDefenseShooter;

    private static bool CoverObstructsFrom(Vector3 origin, PieceController target) =>
        BattleCoverQuery.Find(origin, target) != null;

    private static bool CanExecutePlan(EnemyController piece, AttackPlan plan) =>
        (!NeedsClearShot(piece) || !CoverObstructsFrom(piece.transform.position, plan.Target)) &&
        CanExecuteAttack(piece, plan.Target, plan.Skill);

    private bool TryShooterEvade(EnemyController piece)
    {
        float safeRange = (piece.pieceData.RangedAttack?.rangeValue ?? 0f) * 0.5f;
        if (safeRange <= 0f || !CanMove(piece)) return false;
        var threats = BattleScene.Ins.BM.PlayerController.pieces.Where(p => IsValidTarget(piece, p)).ToList();
        if (threats.Count == 0) return false;
        float initial = threats.Min(p => Vector3.Distance(piece.transform.position, p.transform.position));
        if (initial >= safeRange) return false;
        var candidates = new List<MoveCandidate>();
        for (int i = 0; i < PositionSamples; i++)
        {
            Vector3 point = piece.transform.position + Quaternion.Euler(0, i * 360f / PositionSamples, 0) *
                Vector3.forward * piece.unitAttrCenter.MoveRange;
            if (!BattleScene.Ins.BM.moveManager.TryGetAIMoveDestination(piece.gameObject, point,
                piece.unitAttrCenter.MoveRange, out var destination, out float length, false) || IsOccupied(piece, destination)) continue;
            float safety = threats.Min(p => Vector3.Distance(destination, p.transform.position));
            if (safety <= initial + 0.1f) continue;
            candidates.Add(new MoveCandidate { Position = destination, PathLength = length, Score = safety });
        }
        foreach (var candidate in candidates.OrderByDescending(c => c.Score))
            if (TryMoveTo(piece, candidate.Position)) return true;
        return false;
    }

    private bool TryFleeToEdge(EnemyController piece)
    {
        if (!CanMove(piece)) return false;
        var agent = piece.GetComponent<NavMeshAgent>();
        var vertices = NavMesh.CalculateTriangulation().vertices;
        if (agent == null || vertices.Length == 0) return false;
        float minX = vertices.Min(v => v.x), maxX = vertices.Max(v => v.x);
        float minZ = vertices.Min(v => v.z), maxZ = vertices.Max(v => v.z);
        Vector3 origin = piece.transform.position;
        float margin = Mathf.Max(0.5f, agent.radius + 0.1f); // 到达场地边缘后不继续奔向另一个边缘。
        if (Mathf.Min(Mathf.Min(origin.x - minX, maxX - origin.x), Mathf.Min(origin.z - minZ, maxZ - origin.z)) <= margin) return false;
        Vector3 center = new Vector3((minX + maxX) * 0.5f, origin.y, (minZ + maxZ) * 0.5f);
        var candidates = new List<MoveCandidate>();
        void Consider(Vector3 goal)
        {
            if (BattleScene.Ins.BM.moveManager.TryGetAIMoveDestination(piece.gameObject, goal, float.PositiveInfinity,
                out var destination, out float length, false) && !IsOccupied(piece, destination))
                candidates.Add(new MoveCandidate { Position = destination, PathLength = length });
        }
        Consider(new Vector3(minX + margin, origin.y, origin.z));
        Consider(new Vector3(maxX - margin, origin.y, origin.z));
        Consider(new Vector3(origin.x, origin.y, minZ + margin));
        Consider(new Vector3(origin.x, origin.y, maxZ - margin));
        // 只取导航网格外侧极值点，避免把场地中间的掩体边缘当作撤离终点。
        int stride = Mathf.Max(1, (vertices.Length + 127) / 128); // 限制单次撤离规划的导航路径查询数量。
        for (int i = 0; i < vertices.Length; i += stride)
        {
            Vector3 vertex = vertices[i];
            if (vertex.x > minX + 0.1f && vertex.x < maxX - 0.1f && vertex.z > minZ + 0.1f && vertex.z < maxZ - 0.1f) continue;
            Vector3 goal = vertex + (center - vertex).normalized * margin;
            Consider(goal);
        }
        foreach (var candidate in candidates.OrderBy(c => c.PathLength))
            if (TryMoveTo(piece, candidate.Position)) return true;
        return false;
    }
}
