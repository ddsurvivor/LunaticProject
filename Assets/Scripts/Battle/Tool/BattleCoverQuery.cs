using UnityEngine;

/// <summary>预览、实战和 AI 共用的只读掩体查询；普通墙体不自动变成掩体。</summary>
public static class BattleCoverQuery
{
    public const float SightHeight = 1.2f; // 沿用现行攻击射线相对棋子脚点的高度。

    private const float LowCoverHeight = 4.05f; // 现有矮掩体高 4，留少量导入误差。
    private static readonly int WallLayer = LayerMask.NameToLayer("Wall");
    private static readonly int GroundLayer = LayerMask.NameToLayer("Ground");
    private static readonly int SolidLayers = LayerMask.GetMask("Default", "Ground", "Wall");
    private static readonly RaycastHit[] SightHits = new RaycastHit[16];

    /// <summary>检查两脚点上方的直击线。反向也检测一次，覆盖单面楼板和端点位于碰撞盒内的情况。</summary>
    public static bool IsBlocked(Vector3 origin, Vector3 destination)
    {
        Vector3 delta = destination - origin;
        float distance = delta.magnitude;
        if (distance < 0.001f) return false;
        Vector3 direction = delta / distance;
        Vector3 offset = Vector3.up * SightHeight;
        return HitsSolid(origin + offset, direction, distance) || HitsSolid(destination + offset, -direction, distance);
    }

    private static bool HitsSolid(Vector3 start, Vector3 direction, float distance) =>
        TryFindSolid(start, direction, distance, out _);

    /// <summary>从脚点上方沿击退方向查询最近的实体墙，防止未烘入导航的墙体漏判。</summary>
    internal static bool TryFindKnockbackWall(Vector3 origin, Vector3 direction, float distance, out float wallDistance) =>
        TryFindSolid(origin + Vector3.up * SightHeight, direction, distance, out wallDistance);

    private static bool TryFindSolid(Vector3 start, Vector3 direction, float distance, out float wallDistance)
    {
        int count = Physics.RaycastNonAlloc(start, direction, SightHits, distance, SolidLayers, QueryTriggerInteraction.Ignore);
        // 密集区域命中数超出缓冲时不能漏过实体墙。
        var hits = SightHits;
        if (count == SightHits.Length)
        {
            hits = Physics.RaycastAll(start, direction, distance, SolidLayers, QueryTriggerInteraction.Ignore);
            count = hits.Length;
        }
        wallDistance = float.PositiveInfinity;
        for (int i = 0; i < count; i++)
            if (hits[i].distance < wallDistance && IsSolid(hits[i].collider, false))
                wallDistance = hits[i].distance;
        return wallDistance < float.PositiveInfinity;
    }

    /// <summary>飞行与直击共用实体分类。矮掩体可以射击，但不可作为飞行落点。</summary>
    internal static bool IsSolid(Collider body, bool movement)
    {
        if (body.GetComponentInParent<PieceController>() != null) return false;
        var cover = body.GetComponentInParent<CaverSlot>();
        if (cover != null)
        {
            if (body.gameObject != cover.gameObject && body.CompareTag("Mask")) return false;
            return movement || !cover.ProvidesCover || body.bounds.size.y > LowCoverHeight;
        }
        // Wall 层有些实体墙也带 Mask。Default 层的迷雾遮罩、楼梯和交互区不参与。
        if (body.gameObject.layer == WallLayer || body.gameObject.layer == GroundLayer) return true;
        return !body.CompareTag("Mask") && body.GetComponentInParent<InteractArea>() == null;
    }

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
