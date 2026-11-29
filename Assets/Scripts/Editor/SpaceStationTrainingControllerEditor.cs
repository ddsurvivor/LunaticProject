using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

/// <summary>训练关布置检查沿用控制器 Inspector，不增加 Tools 菜单或改写棋子站位。</summary>
[CustomEditor(typeof(SpaceStationTrainingController))]
public sealed class SpaceStationTrainingControllerEditor : Editor
{
    private string validation;
    private MessageType validationType;

    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();
        EditorGUILayout.HelpBox("棋子位置直接编辑场景 Transform；第二、三波可保持停用。移动标记运行时跟随首个无人机，教学距离由 Movement Stand Off 调整。", MessageType.Info);
        if (GUILayout.Button("检查教学布置")) ValidatePlacement((SpaceStationTrainingController)target);
        if (!string.IsNullOrEmpty(validation)) EditorGUILayout.HelpBox(validation, validationType);
    }

    private void ValidatePlacement(SpaceStationTrainingController training)
    {
        var errors = new List<string>();
        var battle = training.GetComponent<BattleManager>();
        if (training.qiuWu == null || training.firstDrone == null || training.movementTarget == null)
            errors.Add("需要绑定邱悟、首个无人机和移动标记。");
        var players = battle != null && battle.PlayerController != null
            ? battle.PlayerController.pieces : new List<PieceController>();
        foreach (var piece in players.Concat(training.drones).Concat(training.secondWave).Concat(training.thirdWave).Distinct())
        {
            if (piece == null) { errors.Add("棋子列表存在空引用。"); continue; }
            var agent = piece.GetComponent<NavMeshAgent>();
            if (agent == null) continue;
            Vector3 ground = piece.transform.position - Vector3.up * agent.baseOffset;
            var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
            if (!NavMesh.SamplePosition(ground, out var hit, .75f, filter) || Mathf.Abs(hit.position.y - ground.y) > .5f)
                errors.Add(piece.name + " 不在自身可用的同层导航面附近。");
        }
        if (!training.TryGetMovementDestination(out var destination)) errors.Add("无人机旁没有有效教学落点。");
        else if (training.qiuWu != null)
        {
            var agent = training.qiuWu.GetComponent<NavMeshAgent>();
            var path = new NavMeshPath();
            Vector3 origin = training.qiuWu.transform.position - Vector3.up * agent.baseOffset;
            var filter = new NavMeshQueryFilter { agentTypeID = agent.agentTypeID, areaMask = agent.areaMask };
            if (!NavMesh.CalculatePath(origin, destination, filter, path) || path.status != NavMeshPathStatus.PathComplete)
                errors.Add("邱悟起点至教学落点没有完整导航路径。");
            else
            {
                float length = 0f;
                for (int i = 1; i < path.corners.Length; i++) length += Vector3.Distance(path.corners[i - 1], path.corners[i]);
                var data = battle != null ? battle.pieceDataListSO?.GetPieceData(training.qiuWu.pieceID) : null;
                if (data != null && length > data.moveRange) errors.Add("教学路径超过邱悟单次移动范围，请调整场景站位。");
            }
        }
        validationType = errors.Count == 0 ? MessageType.Info : MessageType.Warning;
        validation = errors.Count == 0 ? "导航检查通过；不会改动棋子或标记位置。战斗与教学流程仍需运行验收。" : string.Join("\n", errors);
    }
}
