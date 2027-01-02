using UnityEngine;
using UnityEngine.AI;

/// <summary>跨层追击与移动指挥中心支援共用的起降选点，查询不扣费、不移动棋子。</summary>
internal static class BattleFlight
{
    private const float FloorTolerance = .75f;
    private const float FootClearance = .65f; // PR4-2 的二楼实体地板上表面比导航面高 0.44。
    private static readonly int Solids = LayerMask.GetMask("Default", "Ground", "Wall");
    private static readonly RaycastHit[] Hits = new RaycastHit[24];
    private static readonly Collider[] Bodies = new Collider[32];

    private static bool Ready(PieceController piece, NavMeshAgent agent) =>
        piece != null && piece.isActiveAndEnabled && piece.pieceData != null && !piece.isDead && piece.ableMove &&
        agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh && agent.speed > 0 &&
        (piece is EnemyController enemy && enemy.isActived && enemy.CanFlyBetweenFloors ||
         piece is SceneBattleDevice device && device.HasCommandTurn && device.IsOperational &&
         device.pieceData.canFlyBetweenFloors) &&
        piece.unitAttrCenter.MoveRange > 0 && piece.unitAttrCenter.GetBuffStacks(BuffType.Bind) == 0 &&
        piece.unitAttrCenter.GetBuffStacks(BuffType.Stun) == 0;

    private static NavMeshQueryFilter Filter(NavMeshAgent agent) =>
        new() { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };

    /// <summary>在付款前后确认权限、水平步长、实际目标楼层、占位和整段飞行净空。</summary>
    internal static bool CanLaunch(PieceController piece, NavMeshAgent agent, Vector3 landing)
    {
        if (!Ready(piece, agent)) return false;
        Vector3 start = piece.transform.position;
        return Mathf.Abs(landing.y - start.y) > 1f &&
            BattleRangeRules.Distance(start, landing) <= piece.unitAttrCenter.MoveRange + .001f &&
            NavMesh.SamplePosition(landing, out var hit, .1f, Filter(agent)) &&
            (hit.position - landing).sqrMagnitude < .0001f &&
            HasRoom(agent, landing) && ClearRoute(start, landing, agent.radius);
    }

    /// <summary>先找本次可直飞的落点。超出步长时，返回通向合法起飞点的同层移动目标。</summary>
    internal static bool TryPlan(PieceController piece, Vector3 target, out Vector3 point, out bool fly)
    {
        fly = false;
        point = default;
        if (piece == null) return false;
        var agent = piece.GetComponent<NavMeshAgent>();
        var start = piece.transform.position;
        float height = Mathf.Abs(start.y - target.y);
        if (height <= 1f || !Ready(piece, agent)) return false;
        int cost = GM.Ins.DM.gameConstSO.GetActionPointCost(ActionType.Move) + UnitAttrCenter.FlightExtraCost;
        if (piece.unitAttrCenter.MaxMovePoint < cost) return false;
        var filter = Filter(agent);
        float range = piece.unitAttrCenter.MoveRange;
        float snap = Mathf.Min(height - .1f, range); // 横向寻找平台边缘时不能吸回另一层。
        Vector3 delta = target - start;
        delta.y = 0;
        Vector3 facing = delta.sqrMagnitude > .001f ? delta.normalized : Vector3.forward;
        Vector3 projected = new(start.x, target.y, start.z);
        var path = new NavMeshPath();
        float best = float.PositiveInfinity;
        Vector3 selected = default;

        bool Connected(Vector3 a, Vector3 b) =>
            NavMesh.CalculatePath(a, b, filter, path) && path.status == NavMeshPathStatus.PathComplete;

        void Consider(Vector3 desired, bool direct, Vector3? edge = null)
        {
            if (!NavMesh.SamplePosition(desired, out var floor, snap, filter) ||
                Mathf.Abs(floor.position.y - target.y) > FloorTolerance) return;
            var landing = floor.position;
            float remaining = BattleRangeRules.Distance(landing, target);
            if (remaining >= best) return;
            Vector3 launch = start;
            if (!direct)
            {
                var below = edge ?? new Vector3(landing.x, start.y, landing.z);
                if (!NavMesh.SamplePosition(below, out var takeoff, snap, filter) ||
                    Mathf.Abs(takeoff.position.y - start.y) > FloorTolerance ||
                    BattleRangeRules.Distance(start, takeoff.position) < .4f ||
                    !HasRoom(agent, takeoff.position) || !Connected(start, takeoff.position)) return;
                launch = takeoff.position;
            }
            if (BattleRangeRules.Distance(launch, landing) > range + .001f ||
                !HasRoom(agent, landing) || !ClearRoute(launch, landing, agent.radius) ||
                !Connected(landing, target)) return;
            float score = remaining + BattleRangeRules.Distance(start, launch);
            if (score >= best) return;
            best = score;
            selected = direct ? landing : launch;
        }

        // 先沿目标方向，再向两侧采样，保留绕开落点占用和墙角的余地。
        Consider(projected, true);
        if (delta.magnitude <= range + 3f) Consider(target - facing * 3f, true);
        for (int i = 0; i < 16; i++)
        {
            var direction = Quaternion.Euler(0, i * 22.5f, 0) * facing;
            Consider(projected + direction * range, true);
            Consider(projected + direction * (range * .5f), true);
        }
        if (!float.IsPositiveInfinity(best))
        {
            if (piece.unitAttrCenter.CurMovePoint < cost) return false;
            point = selected;
            fly = true;
            return true;
        }

        // 只向能完成跨层的边缘靠近，不能飞越的宽沟留给楼梯处理。
        int steps = Mathf.Clamp(Mathf.CeilToInt(delta.magnitude / (range * .5f)), 1, 20);
        Vector3 side = Vector3.Cross(facing, Vector3.up) * range * .5f;
        for (int i = 1; i <= steps; i++)
        {
            Vector3 sample = projected + delta * ((float)i / steps);
            Consider(sample, false);
            Consider(sample + side, false);
            Consider(sample - side, false);
        }
        // 近侧落点被墙隔断时，从本层边缘向目标一侧寻找可落地的航线，仍需走到起飞点。
        if (float.IsPositiveInfinity(best) && range > snap)
        {
            var vertices = NavMesh.CalculateTriangulation().vertices;
            foreach (var vertex in vertices)
            {
                if (Mathf.Abs(vertex.y - start.y) > FloorTolerance ||
                    BattleRangeRules.Distance(vertex, target) > delta.magnitude + range) continue;
                var edge = Vector3.MoveTowards(vertex, start, agent.radius * 3f);
                var across = new Vector3(edge.x, target.y, edge.z);
                var toward = (target - across).normalized;
                Consider(across + toward * range, false, edge);
            }
        }
        point = selected;
        return !float.IsPositiveInfinity(best);
    }

    private static bool HasRoom(NavMeshAgent agent, Vector3 point)
    {
        float radius = Mathf.Max(.1f, agent.radius);
        int count = Physics.OverlapSphereNonAlloc(point + Vector3.up * (radius + FootClearance), radius,
            Bodies, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        if (count == Bodies.Length) return false;
        for (int i = 0; i < count; i++)
        {
            var body = Bodies[i];
            var other = body.GetComponentInParent<PieceController>();
            if (other != null)
            {
                if (other.gameObject != agent.gameObject && !other.isDead &&
                    Mathf.Abs(other.transform.position.y - point.y) < 1f) return false;
            }
            else if ((Solids & (1 << body.gameObject.layer)) != 0 && BattleCoverQuery.IsSolid(body, true)) return false;
        }
        return true;
    }

    private static bool ClearRoute(Vector3 from, Vector3 to, float radius)
    {
        float height = Mathf.Max(from.y, to.y) + MoveManager.FlightClearance;
        Vector3 offset = Vector3.up * (radius + FootClearance);
        Vector3 a = new Vector3(from.x, height, from.z) + offset;
        Vector3 b = new Vector3(to.x, height, to.z) + offset;
        return Open(a, from + offset) && Open(a, b) && Open(b, to + offset);

        bool Open(Vector3 start, Vector3 end)
        {
            var d = end - start;
            if (d.sqrMagnitude < .0001f) return true;
            int count = Physics.SphereCastNonAlloc(start, radius, d.normalized, Hits, d.magnitude,
                Solids, QueryTriggerInteraction.Ignore);
            if (count == Hits.Length) return false;
            for (int i = 0; i < count; i++)
                if (BattleCoverQuery.IsSolid(Hits[i].collider, true)) return false;
            return true;
        }
    }
}
