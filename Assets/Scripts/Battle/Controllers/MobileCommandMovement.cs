using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;

/// <summary>移动指挥中心使用独立的支援回合，按导航路径靠近同阵营队伍，不发起普通攻击。</summary>
[DisallowMultipleComponent, RequireComponent(typeof(SceneBattleDevice), typeof(NavMeshAgent))]
public sealed class MobileCommandMovement : MonoBehaviour
{
    private SceneBattleDevice device;
    private NavMeshAgent agent;

    internal void Initialize(SceneBattleDevice owner)
    {
        device = owner;
        agent = GetComponent<NavMeshAgent>();
        // 早期关卡将悬浮高度写在根节点上，只允许吸附到正下方的导航面，不横移到邻近平台。
        var position = transform.position;
        var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
        if (!NavMesh.SamplePosition(position, out var ground, 8f, filter) ||
            ground.position.y > position.y + .75f || Vector2.Distance(new Vector2(position.x, position.z),
                new Vector2(ground.position.x, ground.position.z)) > .75f) return;
        transform.position = ground.position;
        agent.updateRotation = false;
        agent.enabled = true;
    }

    /// <summary>仅由速度调度器调用。无有效同伴、受控或无路时直接结束，不占用移动锁。</summary>
    internal void TakeTurn(BattleManager battle)
    {
        if (!isActiveAndEnabled || !device.IsOperational || !device.ableMove || !agent.isActiveAndEnabled ||
            !(device.radius > 0f) || float.IsInfinity(device.radius) ||
            !agent.isOnNavMesh || device.unitAttrCenter.GetBuffStacks(BuffType.Bind) != 0) return;
        var pieces = battle.SpeedParticipants();
        var allies = pieces.Where(p => !(p is SceneBattleDevice) && BattleRelations.CanSupport(device, p)).ToList();
        if (allies.Count == 0 || device.unitAttrCenter.MoveRange <= 0f) return;
        var center = Vector3.zero;
        foreach (var ally in allies) center += ally.transform.position;
        center /= allies.Count;
        Vector3 start = transform.position, best = start;
        var score = Score(start, allies);
        bool fly = false;
        // 集合点可能在障碍内或悬空，同时评估各成员周边的可达落点。先保证覆盖人数，再靠近队伍。
        void Consider(Vector3 desired)
        {
            if (!battle.moveManager.TryGetAIMoveDestination(gameObject, desired, device.unitAttrCenter.MoveRange,
                out var point, out _) || Occupied(point, pieces)) return;
            var candidate = Score(point, allies);
            if (candidate.covered < score.covered || candidate.covered == score.covered && candidate.distance >= score.distance) return;
            score = candidate;
            best = point;
            fly = false;
        }
        Consider(center);
        foreach (var ally in allies)
        {
            Vector3 p = ally.transform.position;
            // 指挥中心按支援覆盖选点，接管后跟随当前阵营，固定节点不会进入本流程。
            if (device.pieceData.canFlyBetweenFloors &&
                BattleFlight.TryPlan(device, p, out var destination, out bool crossing))
            {
                if (!crossing) Consider(destination);
                else
                {
                    var candidate = Score(destination, allies);
                    if (candidate.covered > score.covered || candidate.covered == score.covered && candidate.distance < score.distance)
                    {
                        best = destination;
                        score = candidate;
                        fly = true;
                    }
                }
            }
            for (int i = 0; i < 8; i++)
                Consider(p + Quaternion.Euler(0, 45 * i, 0) * Vector3.forward * 4f);
        }
        if (fly)
        {
            if (battle.moveManager.ExecuteFlight(gameObject, best, ReturnToIdle) > 0f)
                device.pieceDisplay?.ChangeDisplayState(PieceDisplayState.Move);
            return;
        }
        if ((start - best).sqrMagnitude < 1f || !device.unitAttrCenter.CostMP(ActionType.Move) || device.isDead) return;
        if (battle.moveManager.ExecuteMove(gameObject, ReturnToIdle, best) > 0f)
            device.pieceDisplay?.ChangeDisplayState(PieceDisplayState.Move);
    }

    private (int covered, float distance) Score(Vector3 point, List<PieceController> allies)
    {
        int covered = 0;
        float distance = 0f;
        foreach (var ally in allies)
        {
            float d = Vector3.Distance(point, ally.transform.position);
            if (d <= device.radius) covered++;
            distance += Mathf.Max(4f, d); // 已贴近同伴时留出站位，避免每回合来回微调。
        }
        return (covered, distance);
    }

    private bool Occupied(Vector3 point, List<PieceController> pieces)
    {
        foreach (var other in pieces)
        {
            if (other == device || Mathf.Abs(point.y - other.transform.position.y) > 1f) continue;
            var otherAgent = other.GetComponent<NavMeshAgent>();
            float gap = agent.radius + (otherAgent != null ? otherAgent.radius : 0.5f);
            if ((point - other.transform.position).sqrMagnitude < gap * gap) return true;
        }
        return false;
    }

    private void ReturnToIdle()
    {
        if (device != null && !device.isDead && device.isActiveAndEnabled)
            device.pieceDisplay?.ChangeDisplayState(PieceDisplayState.Idle);
    }

    internal void StopNavigation()
    {
        if (agent != null) agent.enabled = false;
    }
}
