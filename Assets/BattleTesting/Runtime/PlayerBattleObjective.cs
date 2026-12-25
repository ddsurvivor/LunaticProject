using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace Lunatic.BattleTesting
{
    /// <summary>当前目标对玩家策略的约束；交互和连接必须来自玩家已发现信息或剧情明确提示。</summary>
    public sealed class PlayerBattleObjective
    {
        public string id;
        public Vector3? destination;
        public InteractArea interaction;
        public bool prioritizeTravel;
        public int reserveAP, reserveMana; // 当前动作后必须留下的资源，不修改实际费用。
        public int reserveAfterApproach; // 仅限制主动接敌后的剩余行动点，不限制出手和必经路线。
        public bool forbidFriendlyFire = true;
        public readonly List<LadderArea> knownLadders = new List<LadderArea>();
        public readonly HashSet<PieceController> protectedTargets = new HashSet<PieceController>();
    }

    /// <summary>仅在明确给定的已知连接上寻找路线，每段平地路径仍由正式NavMesh验证。</summary>
    public static class PlayerObjectiveNavigation
    {
        private sealed class Node
        {
            internal Vector3 position;
            internal int pair = -1;
            internal LadderArea ladder;
        }

        /// <summary>返回当前目标的第一条移动/攀爬/交互命令；无法规划时保留明确原因。</summary>
        public static PlayerAutoBattleDecision Decide(BattleManager battle, PieceController actor, PlayerBattleObjective objective, out string reason)
        {
            reason = "目标没有可达路径";
            if (objective == null) return null;
            if (objective.interaction != null && actor.CanInteract(objective.interaction, out reason))
                return new PlayerAutoBattleDecision { command = new PlayerBattleCommand {
                    kind = objective.interaction is LadderArea ? PlayerBattleCommandKind.Climb : PlayerBattleCommandKind.Interact,
                    ladder = objective.interaction as LadderArea, interaction = objective.interaction }, reason = "完成目标交互：" + objective.id };
            Vector3? target = objective.destination;
            if (!target.HasValue && objective.interaction != null) target = objective.interaction.transform.position;
            if (!target.HasValue) return null;
            var agent = actor.GetComponent<NavMeshAgent>();
            // 玩家静止时正式移动器会关闭Agent；查询使用当前位置，不改变组件开关。
            if (agent == null || !actor.gameObject.activeInHierarchy) return null;
            var nodes = new List<Node> { new Node { position = actor.transform.position }, new Node { position = target.Value } };
            foreach (var ladder in objective.knownLadders)
            {
                if (ladder == null || !ladder.isActiveAndEnabled || !ladder.ableToTrigger || ladder.upPos == null || ladder.downPos == null) continue;
                if (nodes.Count >= 130) { reason = "已知楼梯超过本次规划预算"; return null; }
                int i = nodes.Count;
                nodes.Add(new Node { position = ladder.downPos.position, pair = i + 1, ladder = ladder });
                nodes.Add(new Node { position = ladder.upPos.position, pair = i, ladder = ladder });
            }
            var cost = new float[nodes.Count];
            var previous = new int[nodes.Count];
            var closed = new bool[nodes.Count];
            for (int i = 0; i < nodes.Count; i++) { cost[i] = float.PositiveInfinity; previous[i] = -1; }
            cost[0] = 0;
            for (int visited = 0; visited < nodes.Count; visited++)
            {
                int best = -1;
                for (int i = 0; i < nodes.Count; i++) if (!closed[i] && (best < 0 || cost[i] < cost[best])) best = i;
                if (best < 0 || float.IsInfinity(cost[best])) break;
                if (best == 1) break;
                closed[best] = true;
                for (int next = 1; next < nodes.Count; next++)
                {
                    if (closed[next] || next == best) continue;
                    float distance;
                    if (nodes[best].pair == next)
                        distance = Mathf.Max(1, GM.Ins.DM.gameConstSO.GetActionPointCost(ActionType.Climb)) * Mathf.Max(1, actor.unitAttrCenter.MoveRange);
                    else if (!TryPath(agent, nodes[best].position, nodes[next].position, out distance)) continue;
                    float candidate = cost[best] + distance;
                    if (candidate >= cost[next]) continue;
                    cost[next] = candidate; previous[next] = best;
                }
            }
            if (previous[1] < 0) return null;
            int first = 1;
            while (previous[first] > 0) first = previous[first];
            // 仅在规划的下一段确实穿过该连接时攀爬，避免到达入口后在两层间来回。
            if (nodes[first].ladder != null)
            {
                int cursor = 1;
                while (previous[cursor] > 0 && previous[cursor] != first) cursor = previous[cursor];
                if (nodes[first].pair == cursor && actor.CanInteract(nodes[first].ladder, out reason))
                    return new PlayerAutoBattleDecision { command = new PlayerBattleCommand { kind = PlayerBattleCommandKind.Climb, ladder = nodes[first].ladder }, reason = "沿已知楼梯路线：" + objective.id };
            }
            if (!battle.moveManager.TryGetAIMoveDestination(actor.gameObject, nodes[first].position, actor.unitAttrCenter.MoveRange, out var point, out _, true)) return null;
            foreach (var other in battle.SpeedParticipants())
            {
                if (other == actor || Mathf.Abs(other.transform.position.y - point.y) >= 1f) continue;
                var otherAgent = other.GetComponent<NavMeshAgent>();
                if (Vector3.Distance(point, other.transform.position) < agent.radius + (otherAgent != null ? otherAgent.radius : .5f))
                { reason = "目标落点暂被占用"; return null; }
            }
            reason = null;
            return new PlayerAutoBattleDecision { command = new PlayerBattleCommand { kind = PlayerBattleCommandKind.Move, position = point }, reason = "沿合法路径推进目标：" + objective.id };
        }

        private static bool TryPath(NavMeshAgent agent, Vector3 from, Vector3 to, out float distance)
        {
            distance = 0;
            if (Mathf.Abs(from.y - to.y) > .75f) return false;
            var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
            if (!NavMesh.SamplePosition(from, out var start, .75f, filter) || Mathf.Abs(start.position.y - from.y) > .75f ||
                !NavMesh.SamplePosition(to, out var end, .75f, filter) || Mathf.Abs(end.position.y - to.y) > .75f) return false;
            // 已站在连接入口时，零长度路径也有效，Unity可能不返回拐点。
            if (Vector3.Distance(start.position, end.position) <= .01f) return true;
            var path = new NavMeshPath();
            if (!NavMesh.CalculatePath(start.position, end.position, filter, path) || path.status != NavMeshPathStatus.PathComplete || path.corners.Length == 0) return false;
            if (Vector3.Distance(path.corners[0], start.position) > .1f || Vector3.Distance(path.corners[path.corners.Length - 1], end.position) > .1f) return false;
            for (int i = 1; i < path.corners.Length; i++) distance += Vector3.Distance(path.corners[i - 1], path.corners[i]);
            return true;
        }
    }
}
