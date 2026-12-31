using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

/// <summary>
/// 梯子交互行为
/// </summary>
public partial class LadderArea : InteractArea
{
    //public List<PieceController> pieces = new();
    //public int maxCapacity = 2;
    public GameObject highlightEffect;

    public Transform upPos;
    public Transform downPos;
    
    public GameObject upFogEffect;// 楼梯上方可以添加迷雾
    public GameObject downFogEffect;
    [SerializeField, Tooltip("仅我方成功攀爬后揭雾，敌方寻路经过时不触发。")]
    private bool onlyPlayerReveals;

    [Header("玩家攀爬黄框（未指定时沿用端点距离）")]
    [SerializeField] private SpriteRenderer downZone;
    [SerializeField] private SpriteRenderer upZone;

    internal bool HasPlayerZones => downZone != null && upZone != null;

    /// <summary>只检查玩家脚点是否处于本层入口，行动费用与出口占用另由 CanInteract 检查。</summary>
    internal bool ContainsPlayer(Vector3 position)
    {
        if (HasPlayerZones) return TryMapPlayerZone(position, out _);
        if (!isActiveAndEnabled || !ableToTrigger || upPos == null || downPos == null) return false;
        var entry = Mathf.Abs(position.y - upPos.position.y) < 1f ? upPos : downPos;
        return Mathf.Abs(position.y - entry.position.y) < 1f &&
            Vector3.Distance(position, entry.position) <= MapController.LadderReach;
    }

    /// <summary>按两端黄框映射玩家的相对站位。只读取绘制范围，移开鼠标隐藏高亮后仍可攀爬。</summary>
    internal bool TryMapPlayerZone(Vector3 position, out Vector3 destination, float inset = 0f)
    {
        destination = default;
        if (!HasPlayerZones || !isActiveAndEnabled || !ableToTrigger || upPos == null || downPos == null) return false;
        bool upper = Mathf.Abs(position.y - upPos.position.y) < 1f;
        if (!upper && Mathf.Abs(position.y - downPos.position.y) >= 1f) return false;
        var from = upper ? upZone : downZone;
        var to = upper ? downZone : upZone;
        var bounds = from.localBounds;
        var delta = from.transform.InverseTransformPoint(position) - bounds.center;
        if (bounds.extents.x <= 0 || bounds.extents.y <= 0 ||
            Mathf.Abs(delta.x) > bounds.extents.x || Mathf.Abs(delta.y) > bounds.extents.y) return false;

        // 两层黄框的中心、朝向及大小均可能不同，不能直接沿用端点之间的世界坐标差。
        var target = to.localBounds;
        destination = to.transform.TransformPoint(target.center + new Vector3(
            delta.x / bounds.extents.x * target.extents.x, delta.y / bounds.extents.y * target.extents.y, 0));
        if (inset > 0f) destination = Vector3.MoveTowards(destination, to.transform.TransformPoint(target.center), inset);
        destination.y = upper ? downPos.position.y : upPos.position.y;
        return true;
    }

    /// <summary>保留场景交互入口，正式玩家操作由 TryInteract 检查行动资格及支付费用。</summary>
    public override void TriggerAction(PieceController piece = null) => TryClimb(piece);

    /// <summary>付款后再次检查出口，移动成功才揭开目标层的门雾。</summary>
    internal bool TryClimb(PieceController piece)
    {
        if (piece == null || !piece.TryGetPlayerLadderLanding(this, out var landing, out _)) return false;
        var agent = piece.GetComponent<NavMeshAgent>();
        // 玩家到达后导航可能已停用，攀爬结束恢复原状态。
        bool enabledBefore = agent.enabled;
        agent.enabled = true;
        bool moved = agent.isOnNavMesh && agent.Warp(landing);
        if (moved) agent.ResetPath();
        agent.enabled = enabledBefore;
        if (!moved) return false;
        OnArrived(piece, landing);
        return true;
    }

    /// <summary>AI在确认入口、落点及占用后提交攀爬。Warp失败时保留原位置，不揭示迷雾。</summary>
    public void TriggerAIAction(PieceController piece, Vector3 landing)
    {
        if (piece == null || !isActiveAndEnabled || !ableToTrigger) return;
        var agent = piece.GetComponent<NavMeshAgent>();
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh || !agent.Warp(landing)) return;
        OnArrived(piece, landing);
    }

    private void OnArrived(PieceController piece, Vector3 landing)
    {
        var fog = Mathf.Abs(landing.y - upPos.position.y) < 1f ? upFogEffect : downFogEffect;
        // 同组的门、雾及阻挡一次关闭，往返楼梯不重复激活敌组。
        if (fog != null && fog.activeSelf && (!onlyPlayerReveals || piece.isPlayerPiece))
        {
            fog.SetActive(false);
            BattleScene.Ins.BM.AIController.OnScanFog(fog);
        }
        BattleScene.Ins.BM.cameraController.SetFollow(piece.transform);
    }

    public Vector3 GetNearPos(Vector3 pos)
    {
        // 随机的xz偏移量
        Vector3 offset = new Vector3(BattleRandom.Range(-1.5f, 1.5f), 0, BattleRandom.Range(-1.5f, 1.5f));
        
        if (Mathf.Abs(pos.y - upPos.position.y) < 1f)
        {
            return upPos.position +offset;
        }
        
        return downPos.position +offset;
    }

    // public void LeaveSlot(PieceController target)
    // {
    //     pieces.Remove(target);
    // }

    // public void StartMove(bool isPlayerTurn)
    // {
    //     // 回合开始时触发，转移所有棋子
    //     for (var index = pieces.Count - 1; index >= 0; index--)
    //     {
    //         var piece = pieces[index];
    //         if (piece.isPlayerPiece == isPlayerTurn)
    //         {
    //             // 如果这个棋子的y坐标与uppos之差小于1，则移动到downpos，否则移动到uppos
    //             if (Mathf.Abs(piece.transform.position.y - upPos.position.y) < 1f)
    //             {
    //                 // 记录棋子与当前的upPos的xz偏差值
    //                 Vector3 offset = piece.transform.position - upPos.position;
    //                 offset.y = 0;
    //                 piece.transform.position = (downPos.position + offset);
    //                 pieces.Remove(piece);
    //             }
    //             else
    //             {
    //                 // 记录棋子与当前的downPos的xz偏差值
    //                 Vector3 offset = piece.transform.position - downPos.position;
    //                 offset.y = 0;
    //                 piece.transform.position = (upPos.position + offset);
    //                 pieces.Remove(piece);
    //             }
    //         }
    //     }
    // }
    
}
