using System.Collections.Generic;
using UnityEngine;

/// <summary>技能范围查询，不修改高亮或保留上一次查询结果。</summary>
public class SkillManager : MonoBehaviour
{
    public PieceController casterPc;
    [SerializeField] private RangeUI rangeUIPrefab;

    /// <summary>旧敌人预制体没有 RangeUI 时，复用场上玩家的范围组件作为模板。</summary>
    public RangeUI EnsureRangeUI(PieceController caster)
    {
        if (caster == null) return null;
        if (caster.rangeUI == null)
        {
            RangeUI template = rangeUIPrefab;
            var players = BattleScene.Ins?.BM?.PlayerController?.pieces;
            if (template == null && players != null)
                foreach (var player in players)
                    if (player != null && player.rangeUI != null) { template = player.rangeUI; break; }
            if (template == null)
            {
                Debug.LogWarning($"{caster.name} 缺少范围 UI 模板，请配置 SkillManager.rangeUIPrefab。", caster);
                return null;
            }
            caster.rangeUI = Instantiate(template, caster.transform);
            caster.rangeUI.transform.localPosition = template.transform.localPosition;
            caster.rangeUI.transform.localRotation = template.transform.localRotation;
            caster.rangeUI.gameObject.SetActive(true);
            caster.rangeUI.CloseRange();
        }
        caster.rangeUI.Bind(caster);
        return caster.rangeUI;
    }

    public List<PieceController> GetTargets(PieceController caster, Transform target, SkillPack skill)
    {
        casterPc = caster;
        return target == null ? new List<PieceController>() : GetTargets(caster, target.position, skill);
    }

    public List<PieceController> GetTargets(PieceController caster, Vector3 targetPosition, SkillPack skill)
    {
        casterPc = caster;
        return SkillTargeting.Query(caster, skill, targetPosition);
    }
}

/// <summary>玩家预览、AI 查询和最终结算共享的范围和目标规则。</summary>
public static class SkillTargeting
{
    public const float SingleTargetRadius = 1f;

    /// <summary>绿的光矛和邱悟两种形态的远攻沿用原扇面，命中范围内的前后排。</summary>
    internal static bool IsPiercingFan(PieceController caster, SkillPack skill) =>
        caster.isPlayerPiece && skill.rangeType == RangeType.Fan && skill.target == SkillTarget.All &&
        (skill.skillId == "87858b481678403e9ac46ba81dae719e" ||
         caster.pieceID is 1 or 101 && caster.pieceData?.RangedAttack == skill);

    /// <summary>输入世界坐标即可查询，不依赖 RangeUI 或鼠标输入。</summary>
    public static List<PieceController> Query(PieceController caster, SkillPack skill, Vector3 targetPosition)
    {
        if (caster == null || skill == null) return new List<PieceController>();
        if (skill.target == SkillTarget.Self)
            return SkillTargeting.Filter(caster, new[] { caster }, skill, caster.transform.position);
        var candidates = new List<PieceController>();
        Vector3 origin = caster.transform.position;
        Vector3 selection = BattleRangeRules.ClampPosition(caster, skill, targetPosition);
        if (skill.IsOrbitalStrike && !BattleRangeRules.CanReach(caster, skill, origin, selection)) return candidates;
        if (IsSupportArea(skill))
            return QueryAreaAllies(caster, selection, skill.explodeRadius, skill.layerSkill);
        if (skill.rangeType == RangeType.Circle && BattleRelations.IsOffensive(skill) && !BattleRangeRules.IsRanged(caster, skill))
        {
            // 单体近战按水平实体查询，不能用脚底三维小球先剔除高大胶囊或抬高的碰撞体。
            foreach (var piece in Object.FindObjectsOfType<PieceController>())
                if (BattleRangeRules.CanReach(caster, skill, origin, piece) &&
                    BattleRangeRules.BodyDistance(selection, piece) <= SingleTargetRadius)
                    candidates.Add(piece);
            return Filter(caster, candidates, skill, selection);
        }
        Vector3 center = selection;
        Vector3 forward = targetPosition - origin;
        forward.y = 0;
        if (forward.sqrMagnitude < 0.0001f) forward = caster.transform.forward;
        forward.Normalize();
        float arcRadius = 0f;
        float radius;
        switch (skill.rangeType)
        {
            case RangeType.Circle: radius = SingleTargetRadius; break;
            case RangeType.Grenade: radius = skill.explodeRadius; break;
            case RangeType.Fan: center = origin; radius = skill.rangeValue; break;
            case RangeType.Nova:
                center = origin;
                radius = skill.explodeRadius > 0 ? skill.explodeRadius : skill.rangeValue;
                break;
            case RangeType.Arc:
                forward = GetArcForward(selection - origin, forward, skill);
                arcRadius = GetArcRadius(skill);
                center = GetArcCenter(origin, forward, skill);
                radius = arcRadius + Mathf.Max(0f, skill.arcWeight) / 2f;
                break;
            default: return candidates;
        }
        bool piercing = IsPiercingFan(caster, skill);
        bool InFan(PieceController piece)
        {
            Vector3 dir = piece.transform.position - origin;
            dir.y = 0;
            return dir.sqrMagnitude >= 1f && dir.sqrMagnitude <= radius * radius &&
                Vector3.Angle(forward, dir) <= skill.rangeAgle / 2f;
        }
        // 瞄准范围按水平脚点绘制。高低差或偏移的碰撞体可能使后排棋子漏出三维球查询。
        if (piercing && BattleScene.Ins?.BM != null)
            foreach (var piece in BattleScene.Ins.BM.SpeedParticipants())
                if (InFan(piece)) candidates.Add(piece);
        foreach (var collider in Physics.OverlapSphere(center, Mathf.Max(0f, radius)))
        {
            var piece = collider.GetComponentInParent<PieceController>();
            if (piece == null) continue;
            if (skill.rangeType == RangeType.Circle &&
                !BattleRangeRules.CanReach(caster, skill, origin, piece)) continue;
            if (skill.rangeType == RangeType.Fan && !InFan(piece)) continue;
            if (skill.rangeType == RangeType.Arc)
            {
                Vector3 dir = piece.transform.position - center;
                dir.y = 0;
                float innerRadius = Mathf.Max(0f, arcRadius - skill.arcWeight / 2f);
                float halfAngle = GetArcHalfAngle(skill);
                Vector3 arcForward = Vector3.Cross(Vector3.up, forward);
                if (dir.sqrMagnitude < innerRadius * innerRadius || dir.sqrMagnitude > radius * radius ||
                    Vector3.Angle(arcForward, dir) > halfAngle + 0.0001f) continue;
            }
            candidates.Add(piece);
        }
        var targets = Filter(caster, candidates, skill, selection);
        // 光矛用首名目标检定。先按敌我关系再按距离选取，避免物理查询顺序让后排或友军先结算。
        if (piercing && targets.Count > 1)
            targets.Sort((a, b) =>
            {
                int side = BattleRelations.CanAttack(caster, b).CompareTo(BattleRelations.CanAttack(caster, a));
                if (side != 0) return side;
                int distance = BattleRangeRules.Distance(origin, a.transform.position)
                    .CompareTo(BattleRangeRules.Distance(origin, b.transform.position));
                return distance != 0 ? distance : a.GetInstanceID().CompareTo(b.GetInstanceID());
            });
        return targets;
    }

    public static Vector3 ClampPosition(Vector3 origin, Vector3 position, float range)
    {
        Vector3 direction = position - origin;
        direction.y = 0;
        return origin + Vector3.ClampMagnitude(direction, Mathf.Max(0f, range));
    }

    /// <summary>地面友方状态在落点统一结算，治疗区另由 HealArea 管理持续效果。</summary>
    public static bool IsSupportArea(SkillPack skill) =>
        skill.target == SkillTarget.Area && skill.rangeType == RangeType.Grenade &&
        skill.buffPacks.Exists(pack => pack != null && pack.target == SkillTarget.Ally);

    /// <summary>预览、落点及治疗区刷新共用友方筛选，每个棋子只返回一次。</summary>
    public static List<PieceController> QueryAreaAllies(PieceController caster, Vector3 center, float radius, bool layerOnly)
    {
        var result = new List<PieceController>();
        var seen = new HashSet<PieceController>();
        foreach (var collider in Physics.OverlapSphere(center, Mathf.Max(0f, radius)))
        {
            var piece = collider.GetComponentInParent<PieceController>();
            if (!seen.Add(piece) || !IsAreaAlly(caster, piece, layerOnly)) continue;
            result.Add(piece);
        }
        return result;
    }

    /// <summary>治疗区可在施法者倒地后继续生效，排除屏障和失效目标。</summary>
    public static bool IsAreaAlly(PieceController caster, PieceController piece, bool layerOnly) =>
        !(piece is RangeBarrier) && IsValid(caster, piece, SkillTarget.Ally, allowDeadCaster: true) &&
        (!layerOnly || Mathf.Abs(caster.transform.position.y - piece.transform.position.y) <= BattleRangeRules.SameLayerTolerance);

    /// <summary>保持弧线长度和曲率，旋转整段弧使其穿过射程内的瞄准点。</summary>
    public static Vector3 GetArcForward(Vector3 aim, Vector3 fallback, SkillPack skill)
    {
        aim.y = 0f;
        float radius = GetArcRadius(skill);
        if (aim.sqrMagnitude < 0.0001f || radius <= 0f) return fallback;
        // 从弧起点到瞄准点的弦与整段弦之间的夹角等于两者半圆心角之差。
        float angle = Mathf.Asin(Mathf.Clamp01(Mathf.Min(aim.magnitude, skill.rangeValue) / (2f * radius))) *
            Mathf.Rad2Deg - GetArcHalfAngle(skill);
        return Quaternion.AngleAxis(angle, Vector3.up) * aim.normalized;
    }

    public static float GetArcRadius(SkillPack skill) =>
        Mathf.Sqrt(skill.arcCenterDis * skill.arcCenterDis + skill.rangeValue * skill.rangeValue / 4f);

    public static float GetArcHalfAngle(SkillPack skill)
    {
        float radius = GetArcRadius(skill);
        return radius > 0f ? Mathf.Asin(Mathf.Clamp01(skill.rangeValue / (2f * radius))) * Mathf.Rad2Deg : 0f;
    }

    public static Vector3 GetArcCenter(Vector3 origin, Vector3 forward, SkillPack skill) =>
        origin - Vector3.Cross(Vector3.up, forward.normalized) * skill.arcCenterDis +
        forward.normalized * skill.rangeValue / 2f;

    /// <summary>按阵营选择存活队友；includeSelf 控制是否包含施法者。</summary>
    public static List<PieceController> SelectAllies(PieceController caster,
        IEnumerable<PieceController> candidates, bool includeSelf = true)
    {
        var result = new List<PieceController>();
        var seen = new HashSet<PieceController>();
        if (caster == null || candidates == null) return result;
        foreach (var candidate in candidates)
            if (IsValid(caster, candidate, SkillTarget.Ally) && (includeSelf || candidate != caster) && seen.Add(candidate))
                result.Add(candidate);
        return result;
    }

    public static bool IsValid(PieceController caster, PieceController target, SkillPack skill)
    {
        // 同一爆炸球可能重叠多层碰撞体，预览和落弹分别重验当前脚点。
        if (skill?.IsOrbitalStrike == true && (target == null ||
            BattleScene.Ins?.BM?.OrbitalSupport?.CanStrike(target.transform.position) != true)) return false;
        if (skill != null && skill.hackDevice && (!(target is SceneBattleDevice device) ||
            caster == null || !caster.isPlayerPiece || device.isPlayerPiece)) return false;
        // 旧存档或外部命令即使持有技能引用，也不能在苹果树训练以外使用强制接管。
        if (skill?.skillId == SkillPack.AdultGreenHackId &&
            BattleScene.Ins?.BM?.AppleTraining?.CanUseForcedTakeover(caster) != true) return false;
        if (target is RangeBarrier && (skill?.attackPacks == null || skill.attackPacks.Count == 0)) return false;
        if (MemeService.IsTakeoverRelay(caster, target, skill))
            return (!skill.layerSkill || Mathf.Abs(caster.transform.position.y - target.transform.position.y) <= BattleRangeRules.SameLayerTolerance) &&
                BattleScene.Ins?.BM?.memeService?.CanTargetRelay(caster, target, skill) == true;
        return skill != null && (!BattleRelations.IsOffensive(skill) || BattleRelations.CanInitiateAttack(caster)) && IsValid(caster, target, skill.target, skill.AllowDeadCaster) &&
            (!skill.layerSkill || Mathf.Abs(caster.transform.position.y - target.transform.position.y) <= BattleRangeRules.SameLayerTolerance);
    }

    public static bool IsValid(PieceController caster, PieceController target, SkillTarget targetType, bool allowDeadCaster = false)
    {
        if (caster == null || (caster.isDead && !allowDeadCaster) || target == null ||
            !target.gameObject.activeInHierarchy) return false;
        if (target.GetComponent<SelfRevive>()?.IsCompletingTrueDeath == true) return false;
        if (target is RangeBarrier barrier && !barrier.IsActive) return false;
        if (target is SceneBattleDevice device && !device.IsInitialized) return false;
        bool ally = BattleRelations.CanSupport(caster, target);
        if (targetType == SkillTarget.AllyBody) return ally && target.isDead;
        if (target.isDead) return false;
        switch (targetType)
        {
            case SkillTarget.Enemy:
            case SkillTarget.EnemyAll:
            case SkillTarget.FarthestEnemy: return BattleRelations.CanAttack(caster, target) && BuffManager.CanTarget(caster, target);
            case SkillTarget.Ally: return ally;
            case SkillTarget.Self: return caster == target;
            case SkillTarget.All: return true;
            // Area 的预览对象不参加逐个攻击判定，落点效果由 ApplySKillEffectOnce 负责。
            default: return false;
        }
    }

    public static List<PieceController> Filter(PieceController caster, IEnumerable<PieceController> candidates,
        SkillPack skill, Vector3 selectionPosition)
    {
        var result = new List<PieceController>();
        if (caster == null || skill == null) return result;
        if (skill.target == SkillTarget.Self)
        {
            if (IsValid(caster, caster, skill)) result.Add(caster);
            return result;
        }
        if (candidates == null) return result;
        bool blast = BattleRangeRules.IsBlastPoint(skill);
        if (blast && !BattleRangeRules.HasClearShot(caster, skill, caster.transform.position, selectionPosition)) return result;
        var seen = new HashSet<PieceController>();
        foreach (var candidate in candidates)
        {
            if (!IsValid(caster, candidate, skill) || !seen.Add(candidate)) continue;
            // 直击逐个过滤后再选最近或最远目标，爆炸只检查一次落点。
            if (blast || BattleRangeRules.HasClearShot(caster, skill, caster.transform.position, candidate.transform.position))
                result.Add(candidate);
        }
        bool farthest = skill.target == SkillTarget.FarthestEnemy;
        bool single = skill.target is SkillTarget.Enemy or SkillTarget.Ally or SkillTarget.AllyBody || farthest;
        if (single && result.Count > 1)
        {
            Vector3 origin = farthest ? caster.transform.position : selectionPosition;
            result.Sort((a, b) =>
            {
                int order = (a.transform.position - origin).sqrMagnitude.CompareTo((b.transform.position - origin).sqrMagnitude);
                if (farthest) order = -order;
                return order != 0 ? order : a.GetInstanceID().CompareTo(b.GetInstanceID());
            });
            result.RemoveRange(1, result.Count - 1);
        }
        return result;
    }
}
