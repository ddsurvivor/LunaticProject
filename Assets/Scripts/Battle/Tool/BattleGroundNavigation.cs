using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

/// <summary>把战场的实体碰撞补到地面导航上，并检查实际经过的线段。</summary>
internal sealed class BattleGroundNavigation
{
    private const float FootClearance = .45f; // 留出二楼导航面与实心楼板之间的高度差，斜墙贴地顶面也不应卡脚。
    private const float ProbeRadius = .08f; // 导航已经为棋子半径留边，扫掠只检查中心经过的实体。
    private static readonly int Wall = LayerMask.NameToLayer("Wall");
    private static readonly int Layers = LayerMask.GetMask("Default", "Wall");
    private readonly RaycastHit[] hits = new RaycastHit[32];
    private readonly List<(Collider body, NavMeshObstacle obstacle)> added = new();

    private static bool Blocks(Collider body)
    {
        if (body.isTrigger || (Layers & (1 << body.gameObject.layer)) == 0 ||
            body.GetComponentInParent<PieceController>(true) != null || body.GetComponentInParent<LadderArea>(true) != null) return false;
        // 旧掩体子 Mask 和直接贴在美术图上的选取面不能封路。独立 Wall/Box 即使带 Mask 仍是墙。
        var cover = body.GetComponentInParent<CaverSlot>(true);
        if (cover != null) return cover.gameObject == body.gameObject || !body.CompareTag("Mask");
        if (body.gameObject.layer != Wall && (body.GetComponentInParent<InteractArea>(true) != null ||
            body is BoxCollider box && body.GetComponent<SpriteRenderer>() != null &&
            Mathf.Abs(box.size.z * box.transform.lossyScale.z) < .25f)) return false;
        return BattleCoverQuery.IsSolid(body, true);
    }

    /// <summary>仅在当前战场加载时补齐缺失的阻挡，保留手工 NavBox、平台和门的配置。</summary>
    internal void Install(Scene scene)
    {
        var agents = Object.FindObjectsOfType<NavMeshAgent>();
        foreach (var root in scene.GetRootGameObjects())
        foreach (var body in root.GetComponentsInChildren<Collider>(true))
        {
            if (!body.enabled || !Blocks(body) || body.GetComponent<NavMeshObstacle>() != null) continue;
            Vector3 center, size;
            if (body is BoxCollider box)
            {
                center = box.center;
                size = box.size;
                if (Mathf.Abs(box.transform.up.y) < .999f && box.gameObject.activeInHierarchy)
                    PreserveStarts(box, agents, ref center, ref size);
            }
            else if (body is MeshCollider mesh && mesh.sharedMesh != null)
            {
                // 旧战场的 ProBuilder 墙使用本地网格包围盒，沿用物体自身朝向和缩放。
                var bounds = mesh.sharedMesh.bounds;
                center = bounds.center;
                size = bounds.size;
            }
            else continue;

            var obstacle = body.gameObject.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = center;
            obstacle.size = size;
            obstacle.carveOnlyStationary = false;
            obstacle.carving = true;
            added.Add((body, obstacle));
        }
    }

    // 斜墙切割会外扩半径和跨步高度。只在贴墙出生的一侧抵消留边，避免加载时挤走棋子。
    private static void PreserveStarts(BoxCollider box, NavMeshAgent[] agents, ref Vector3 center, ref Vector3 size)
    {
        var lower = Vector3.zero;
        var upper = Vector3.zero;
        var scale = box.transform.lossyScale;
        foreach (var agent in agents)
        {
            if (!agent.enabled || agent.gameObject.scene != box.gameObject.scene) continue;
            var point = agent.transform.position;
            var delta = point - box.ClosestPoint(point);
            var settings = NavMesh.GetSettingsByID(agent.agentTypeID);
            if (delta == Vector3.zero || delta.magnitude > Mathf.Max(settings.agentClimb, settings.agentRadius)) continue;
            var normal = box.transform.InverseTransformDirection(delta.normalized);
            for (int i = 0; i < 3; i++)
            {
                if (Mathf.Abs(normal[i]) < .9f || Mathf.Abs(scale[i]) < .0001f) continue;
                float rise = Mathf.Abs(delta.normalized.y);
                float margin = Mathf.Lerp(settings.agentRadius + ProbeRadius,
                    Mathf.Max(0f, settings.agentClimb - delta.magnitude), rise * rise);
                float inset = Mathf.Min(size[i] * .25f, margin / Mathf.Abs(scale[i]));
                if (normal[i] * scale[i] > 0) upper[i] = Mathf.Max(upper[i], inset);
                else lower[i] = Mathf.Max(lower[i], inset);
            }
        }
        center += (lower - upper) * .5f;
        size -= lower + upper;
    }

    /// <summary>门随物体停用时由 Unity 自动撤销切割，单独关碰撞时也要撤销。</summary>
    internal void SyncEnabled()
    {
        foreach (var (body, obstacle) in added)
        {
            if (obstacle == null) continue;
            bool enabled = body != null && body.enabled && !body.isTrigger;
            if (obstacle.enabled != enabled) obstacle.enabled = enabled;
        }
    }

    /// <summary>导航切割可能延迟一帧，提交前按真实起点和每个拐点重新检查。</summary>
    internal bool ClearPath(Vector3 from, NavMeshPath path)
    {
        if (path.status != NavMeshPathStatus.PathComplete) return false;
        var corners = path.corners;
        if (corners.Length < 2) return false;
        foreach (var corner in corners)
        {
            if (!ClearStep(from, corner)) return false;
            from = corner;
        }
        return true;
    }

    /// <summary>扫过本帧实际位移，防止高速转弯抄近路，脚下楼板和其他棋子不参与。</summary>
    internal bool ClearStep(Vector3 from, Vector3 to)
    {
        Vector3 step = to - from;
        float length = step.magnitude;
        if (length < .0001f) return true;
        // 单面网格和起步时已擦到胶囊的薄墙需要从另一端复核。
        Vector3 direction = step / length;
        return Open(from, direction, length) && Open(to, -direction, length);
    }

    private bool Open(Vector3 from, Vector3 direction, float length)
    {
        int count = Physics.CapsuleCastNonAlloc(from + Vector3.up * (FootClearance + ProbeRadius), from + Vector3.up * 1.65f,
            ProbeRadius, direction, hits, length, Layers, QueryTriggerInteraction.Ignore);
        if (count == hits.Length) return false;
        for (int i = 0; i < count; i++)
            if (Blocks(hits[i].collider)) return false;
        return true;
    }
}
