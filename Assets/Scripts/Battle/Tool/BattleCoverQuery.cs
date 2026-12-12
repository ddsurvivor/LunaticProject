using UnityEngine;

/// <summary>预览、实战和 AI 共用的只读掩体查询；普通墙体不自动变成掩体。</summary>
public static class BattleCoverQuery
{
    public const float SightHeight = 1.2f; // 沿用现行攻击射线相对棋子脚点的高度。

    /// <summary>攻击线命中且目标靠近实体表面的有效掩体中，选最高等级；同级按实例 ID 稳定选择。</summary>
    public static CaverSlot Find(Vector3 attackerPosition, PieceController target)
    {
        if (target == null) return null;
        return Find(attackerPosition, target.transform.position, target);
    }

    /// <summary>按预计落点执行与实际受击相同的攻击方向查询；目标本身仍用于排除角色碰撞体。</summary>
    public static CaverSlot Find(Vector3 attackerPosition, Vector3 targetPosition, PieceController target)
    {
        if (target == null) return null;
        Vector3 start = attackerPosition + Vector3.up * SightHeight;
        Vector3 end = targetPosition + Vector3.up * SightHeight;
        Vector3 direction = end - start;
        if (direction.sqrMagnitude < 0.000001f) return null;
        float protection = GM.Ins.DM.gameConstSO.CoverProtectionDistance;
        CaverSlot best = null;
        foreach (var hit in Physics.RaycastAll(start, direction.normalized, direction.magnitude,
                     Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
        {
            var cover = hit.collider.GetComponentInParent<CaverSlot>();
            if (cover == null || !cover.ProvidesCover ||
                hit.collider.GetComponentInParent<PieceController>() != null) continue;
            Vector3 closest = hit.collider.ClosestPoint(targetPosition);
            if ((closest - targetPosition).sqrMagnitude > protection * protection + 0.00001f) continue;
            if (best == null || cover.Level > best.Level ||
                cover.Level == best.Level && cover.GetInstanceID() < best.GetInstanceID()) best = cover;
        }
        return best;
    }

    /// <summary>查找能从任一当前敌对棋子方向保护目标的掩体，供进入反馈和可达落点预览使用。</summary>
    public static CaverSlot FindAgainstOpponents(PieceController target, Vector3 targetPosition)
    {
        var battle = BattleScene.Ins?.BM;
        if (target == null || battle == null || !battle.IsBattleRunning || target.isDead) return null;
        var opponents = target.isPlayerPiece ? battle.AIController?.pieces : battle.PlayerController?.pieces;
        if (opponents == null) return null;
        CaverSlot best = null;
        foreach (var attacker in opponents)
        {
            if (attacker == null || attacker.isDead || !attacker.gameObject.activeInHierarchy ||
                attacker is EnemyController enemy && !enemy.isActived) continue;
            var cover = Find(attacker.transform.position, targetPosition, target);
            if (cover != null && (best == null || cover.Level > best.Level ||
                cover.Level == best.Level && cover.GetInstanceID() < best.GetInstanceID())) best = cover;
        }
        return best;
    }
}
