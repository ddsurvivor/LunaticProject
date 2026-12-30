using DG.Tweening;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Events;

public class MoveManager : MonoBehaviour
{
    [Header("引用对象")] [SerializeField] private LineRenderer pathRenderer; // 全局公用的路径渲染器

    private NavMeshPath tempPath;
    private Vector3 lastValidPreviewPosition; // 记录上一次成功渲染的有效目标点

    private NavMeshAgent agent;
    private UnityAction onReachDestination; // 存储外部传进来的回调函数
    private bool isTracking = false;
    private PieceController movementAudioPiece; // 当前导航的音效所有者，Agent失效后仍可清理。
    private float movementDeadline;
    public const float FlightClearance = 6.5f; // 越过高层边缘的 5.3 米护墙，保留机体净空。
    private Vector3[] flightPath; // 非空时沿起飞、平移、降落三段移动。
    private int flightSegment;
    private bool flightUpdatePosition; // 飞行结束时归还 Agent 原有的位置写入设置。
    private float? speedBeforeSlow; // 单次移动结束或中断后归还导航速度。
    public bool IsMoving => isTracking;
    public PieceController MovingPiece => isTracking && agent != null ? agent.GetComponent<PieceController>() : null;
    private GameObject previewPawn;
    private bool hasValidMovePreview;
    private Material pathMaterial; // 路径独占的运行时深度材质。
    private LineRenderer enemyMovePath; // 普通敌人执行中的独立路径，不占用玩家预览线。

    public bool TryGetPreviewPosition(GameObject pawnObject, out Vector3 position)
    {
        position = lastValidPreviewPosition;
        return hasValidMovePreview && previewPawn == pawnObject;
    }

    private void Awake()
    {
        tempPath = new NavMeshPath();
        pathMaterial = BattleRangeStyle.CreateMaterial();
        if (pathRenderer != null)
        {
            BattleRangeStyle.Configure(pathRenderer, pathMaterial, BattleRangeStyle.Move);
            BattleRangeStyle.SetDashed(pathRenderer);
        }
    }

    private void Update()
    {
        if (!isTracking) return;
        if (flightPath != null)
        {
            UpdateFlight();
            return;
        }
        // 死亡、导航失效或被阻挡超时都要释放行动锁，不能卡住整场 AI 回合。
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh ||
            Time.time >= movementDeadline)
        {
            if (agent != null && agent.isActiveAndEnabled && agent.isOnNavMesh) agent.ResetPath();
            FinishMovement();
            return;
        }
        // 指挥中心的光环随位置实时结算，等导航停稳再交棒，避免回合结束后覆盖范围漂移。
        bool command = movementAudioPiece is SceneBattleDevice device && device.HasCommandTurn;
        float tolerance = command ? agent.stoppingDistance + .001f : agent.stoppingDestinationDistance();
        if (!agent.pathPending && agent.remainingDistance <= tolerance &&
            (!agent.hasPath || agent.velocity.sqrMagnitude <= (command ? .0001f : 2f)))
        {
            FinishMovement(true);
            return;
        }
        UpdateEnemyMovePath();
        movementAudioPiece?.UpdateMovementAudio(Time.deltaTime > 0 && !agent.isStopped && agent.hasPath &&
            agent.velocity.sqrMagnitude > .0001f && BattleScene.Ins?.BM?.IsBattleRunning == true);
    }

    private void RestoreMoveSpeed()
    {
        if (speedBeforeSlow.HasValue && agent != null) agent.speed = speedBeforeSlow.Value;
        speedBeforeSlow = null;
    }

    private void FinishMovement(bool reached = false)
    {
        RestoreMoveSpeed();
        StopMovementAudio();
        var finishedPiece = agent != null ? agent.GetComponent<PieceController>() : null;
        var callback = onReachDestination;
        isTracking = false;
        onReachDestination = null;
        HideEnemyMovePath();
        if (pathRenderer != null) pathRenderer.gameObject.SetActive(false);
        ResetPreviewState();
        if (finishedPiece != null) BattleScene.Ins.BM.orderManager.OnUnityMoveEnd(finishedPiece);
        callback?.Invoke();
        BattleScene.Ins.BM.CompleteUndoableMove(finishedPiece, reached);
        BattleScene.Ins.BM.Training?.OnMovementFinished(finishedPiece, reached);
    }

    /*/// <summary>
    /// 【新增公共接口】实时预览移动路径（带防抖与性能优化）
    /// </summary>
    /// <param name="pawnObject">当前选中的棋子</param>
    /// <param name="hoverPosition">当前鼠标悬停的世界坐标</param>
    /// <param name="maxDistance">棋子最大移动范围</param>
    public void PreviewMove(GameObject pawnObject, Vector3 hoverPosition, float maxDistance)
    {
        if (pawnObject == null || pathRenderer == null) return;
        pathRenderer.gameObject.SetActive(true);

        // 性能优化点 1：如果鼠标移动距离非常微小，直接拦截，不进行任何寻路计算
        if (Vector3.Distance(hoverPosition, lastValidPreviewPosition) < mouseMoveThreshold)
        {
            return;
        }

        NavMeshAgent agent = pawnObject.GetComponent<NavMeshAgent>();
        if (agent == null) return;

        // 2. 计算路径
        if (NavMesh.CalculatePath(agent.transform.position, hoverPosition, NavMesh.AllAreas, tempPath))
        {
            float totalPathLength = CalculatePathLength(tempPath);

            // 3. 距离判定
            if (totalPathLength <= maxDistance)
            {
                // 可到达：更新 LineRenderer，并更新“最后有效位置”
                DrawPath(tempPath);
                lastValidPreviewPosition = hoverPosition;
            }
            // 如果不可到达（totalPathLength > maxDistance），代码什么都不做
            // 这样 LineRenderer 就会自然而然地保持上一次合法的路径状态
        }
    }*/

    


    /// <summary>
    /// 【优化升级版】实时预览移动路径（超出范围自动截断）
    /// </summary>
    /// <param name="pawnObject">当前选中的棋子</param>
    /// <param name="hoverPosition">当前鼠标悬停的世界坐标</param>
    /// <param name="maxDistance">棋子最大移动范围</param>
    public void PreviewMove(GameObject pawnObject, Vector3 hoverPosition, float maxDistance)
    {
        if (pawnObject == null || pathRenderer == null) return;
        if (previewPawn != pawnObject)
        {
            ResetPreviewState();
            previewPawn = pawnObject;
        }
        pathRenderer.gameObject.SetActive(true);
        // 同一鼠标位置下，移动预算、起点和动态障碍变化也必须重查。
        var navigation = pawnObject.GetComponent<NavMeshAgent>();
        tempPath ??= new NavMeshPath();
        hasValidMovePreview = false;
        if (navigation == null || maxDistance <= 0f ||
            !NavMesh.CalculatePath(navigation.transform.position, hoverPosition,
                new NavMeshQueryFilter { agentTypeID = navigation.agentTypeID, areaMask = navigation.areaMask }, tempPath) ||
            tempPath.status != NavMeshPathStatus.PathComplete || tempPath.corners.Length < 2)
        {
            lastValidPreviewPosition = Vector3.positiveInfinity;
            ClearPathLine();
            return;
        }
        float totalPathLength = CalculatePathLength(tempPath);
        if (totalPathLength <= maxDistance)
        {
            DrawPath(tempPath);
            lastValidPreviewPosition = tempPath.corners[tempPath.corners.Length - 1];
        }
        else lastValidPreviewPosition = DrawAndGetCroppedPath(tempPath, maxDistance);
        hasValidMovePreview = true;
    }

    /// <summary>只读 AI 寻路：返回实际落点和路程，不绘线、不切换 Agent、不覆盖玩家预览。</summary>
    public bool TryGetAIMoveDestination(GameObject pawnObject, Vector3 desired, float maxDistance,
        out Vector3 destination, out float pathLength, bool allowTruncate = true)
    {
        destination = default;
        pathLength = 0f;
        if (pawnObject == null || maxDistance <= 0f) return false;
        var navigation = pawnObject.GetComponent<NavMeshAgent>();
        if (navigation == null || !pawnObject.activeInHierarchy) return false;
        var filter = new NavMeshQueryFilter { agentTypeID = navigation.agentTypeID, areaMask = navigation.areaMask };

        // 1. 小范围吸附，防止把不可达点吸到很远或另一层楼。
        if (!NavMesh.SamplePosition(desired, out var end, 0.75f, filter) ||
            Mathf.Abs(end.position.y - desired.y) > 0.75f) return false;
        if (!NavMesh.SamplePosition(pawnObject.transform.position, out var start, 0.75f, filter)) return false;
        var path = new NavMeshPath();
        if (!NavMesh.CalculatePath(start.position, end.position, filter, path) ||
            path.status != NavMeshPathStatus.PathComplete || path.corners.Length < 2) return false;

        // 2. 攻击规划要求完整路径在预算内；执行移动时可沿路径截取本次步长。
        pathLength = CalculatePathLength(path);
        if (!allowTruncate && pathLength > maxDistance + 0.01f) return false;
        destination = end.position;
        if (pathLength > maxDistance)
        {
            float remaining = maxDistance;
            for (int i = 1; i < path.corners.Length; i++)
            {
                float segment = Vector3.Distance(path.corners[i - 1], path.corners[i]);
                if (segment > remaining)
                {
                    destination = Vector3.Lerp(path.corners[i - 1], path.corners[i], remaining / segment);
                    break;
                }
                remaining -= segment;
            }
            pathLength = maxDistance;
        }

        // 3. 原地或过短的移动不算可行行动，避免贴边时空耗行动力。
        return Vector3.Distance(pawnObject.transform.position, destination) > 0.4f &&
            pathLength > Mathf.Max(0.4f, navigation.stoppingDistance);
    }

    /// <summary>
    /// 【智能版 AI 专属接口】预测 AI 移动路径（目标点非法时自动贴墙/吸附网格边缘 + 超出范围自动截断）
    /// </summary>
    /// <param name="pawnObject">AI 棋子对象</param>
    /// <param name="targetPosition">AI 企图移动的目标点</param>
    /// <param name="maxDistance">AI 最大移动范围</param>
    /// <returns>是否有可达路径。如果返回 false，建议 AI 放弃本次移动</returns>
    public bool PreviewAIMove(GameObject pawnObject, Vector3 targetPosition, float maxDistance)
    {
        if (pawnObject == null || pathRenderer == null) return false;

        NavMeshAgent agent = pawnObject.GetComponent<NavMeshAgent>();
        if (agent == null || !agent.gameObject.activeInHierarchy) return false;
        SetupMovementPriorities(pawnObject);

        Vector3 startPosition = agent.transform.position;
        Vector3 safeTargetPosition = targetPosition;

        // 1. 边缘阻挡检测：从当前位置向目标点发射导航射线
        NavMeshHit hit;
        /*if (NavMesh.Raycast(startPosition, targetPosition, out hit, NavMesh.AllAreas))
        {
            // 射线被阻挡，说明目的地在网格外部或墙内，修正为撞墙的边缘临界点
            safeTargetPosition = hit.position;
        }*/

        // 2. 严谨性兜底：将点垂直吸附到就近的网格表面
        if (!NavMesh.SamplePosition(safeTargetPosition, out hit, 5.0f, NavMesh.AllAreas))
        {
            // 如果方圆 5 米内依然找不到任何网格（比如起点本身非法或掉出地图），直接拦截
            Debug.LogWarning($"[MoveManager] AI 目标点 {targetPosition} 彻底非法，无法修正到网格边缘。");
            return false;
        }

        safeTargetPosition = hit.position;

        // 3. 计算完整的寻路路径
        // 注意：如果起点和安全终点过近（例如已经贴墙且就在原地），CalculatePath 依旧会返回 true 并生成 1 个 corner
        if (NavMesh.CalculatePath(startPosition, safeTargetPosition, NavMesh.AllAreas, tempPath))
        {
            // 健壮性检查：如果路径状态无效，或者属于不可达的孤岛路径
            if (tempPath.status == NavMeshPathStatus.PathInvalid || tempPath.corners.Length == 0)
            {
                return false;
            }

            // 激活路径渲染器
            pathRenderer.gameObject.SetActive(true);
            float totalPathLength = CalculatePathLength(tempPath);

            // 4. 距离步长判定
            if (totalPathLength <= maxDistance)
            {
                // 情况 A：在行动力范围内，且已经贴墙/到位，正常绘制
                DrawPath(tempPath);
                lastValidPreviewPosition = safeTargetPosition;
            }
            else
            {
                // 情况 B：虽然修正到了边缘，但是边缘距离太远，超出了最大行动力！
                // 沿着导航折线截取最大距离的点，并进行裁剪渲染
                Vector3 croppedPoint = DrawAndGetCroppedPath(tempPath, maxDistance);
                lastValidPreviewPosition = croppedPoint;
            }

            return true; // 成功找到并规划了有效路径（无论是完整路径还是截断路径）
        }

        return false; // 寻路计算彻底失败
    }

    /// <summary>
    /// 核心高效率函数：一边裁剪路径线段，一边直接把坐标喂给 LineRenderer，并返回最终截断点的坐标
    /// </summary>
    private Vector3 DrawAndGetCroppedPath(NavMeshPath path, float maxDistance)
    {
        if (path.corners.Length < 2) return path.corners[0];

        // 使用一个临时的动态列表来存储裁剪后的顶点
        System.Collections.Generic.List<Vector3> croppedCorners =
            new System.Collections.Generic.List<Vector3>();

        float accumulatedDistance = 0f;
        // 放入起点（同样垫高 0.08m 规避闪烁）
        croppedCorners.Add(path.corners[0] + Vector3.up * 0.08f);

        Vector3 finalPoint = path.corners[0];

        for (int i = 0; i < path.corners.Length - 1; i++)
        {
            Vector3 start = path.corners[i];
            Vector3 end = path.corners[i + 1];
            float segmentLength = Vector3.Distance(start, end);

            // 检查加上当前这段线段后是否会超过最大行动力
            if (accumulatedDistance + segmentLength >= maxDistance)
            {
                // 计算当前线段还剩下多少额度可以用
                float remainingDistance = maxDistance - accumulatedDistance;
                float percent = remainingDistance / segmentLength;

                // 线性插值精准算出临界点的 3D 坐标
                finalPoint = Vector3.Lerp(start, end, percent);
                croppedCorners.Add(finalPoint + Vector3.up * 0.08f);
                break; // 已经达到最大距离，立刻切断循环
            }

            // 没超限，正常塞入拐点
            accumulatedDistance += segmentLength;
            finalPoint = end;
            croppedCorners.Add(end + Vector3.up * 0.08f);
        }

        // 将裁剪完的顶点数组一次性推给 LineRenderer
        pathRenderer.positionCount = croppedCorners.Count;
        pathRenderer.SetPositions(croppedCorners.ToArray());

        return finalPoint; // 返回这个截断点，用于更新实体移动目标
    }

    /// <summary>切换棋子或取消移动时清除落点、路径及导航优先级。</summary>
    public void ResetPreviewState()
    {
        hasValidMovePreview = false;
        previewPawn = null;
        lastValidPreviewPosition = Vector3.positiveInfinity;
        RestoreAllMovementPriorities();
        ClearPathLine();
    }

    /// <summary>
    /// 【优化版】在棋子真正开始平移前调用，直接让其他静止棋子“隐形”，规避二人转
    /// </summary>
    public void SetupMovementPriorities(GameObject movingPawn)
    {
        if (movingPawn == null) return;

        // 1. 激活并初始化当前移动棋子的 Agent
        NavMeshAgent movingAgent = movingPawn.GetComponent<NavMeshAgent>();
        if (movingAgent != null)
        {
            movingAgent.enabled = true;
            movingAgent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            movingAgent.avoidancePriority = 99;
        }

        if (BattleScene.Ins == null || BattleScene.Ins.BM == null) return;

        // 2. 遍历所有棋子，让静止的棋子完全不参与避障计算（变成空气）
        SetOtherAgentsAvoidance(movingPawn, false);
    }

    /// <summary>
    /// 【新增】当移动结束时，恢复全场棋子的基本避障设置
    /// </summary>
    private void RestoreAllMovementPriorities()
    {
        if (BattleScene.Ins == null || BattleScene.Ins.BM == null) return;

        // 传入 null 代表没有移动棋子，全场恢复默认
        SetOtherAgentsAvoidance(null, false);
    }

// 提取的辅助内部方法：用来批量开启/关闭其他棋子的避障
    private void SetOtherAgentsAvoidance(GameObject movingPawn, bool enableAvoidance)
    {
        var bm = BattleScene.Ins.BM;

        // 处理玩家棋子
        if (bm.PlayerController?.pieces != null)
        {
            foreach (var piece in bm.PlayerController.pieces)
            {
                if (piece == null || piece.gameObject == movingPawn) continue;
                var agent = piece.gameObject.GetComponent<NavMeshAgent>();
                if (agent != null)
                {
                    agent.enabled = enableAvoidance;
                    /*// 如果不参与避障，直接设为 NoAvoidance，杜绝二人转；恢复时设为默认
                    agent.obstacleAvoidanceType = enableAvoidance
                        ? ObstacleAvoidanceType.LowQualityObstacleAvoidance
                        : ObstacleAvoidanceType.NoObstacleAvoidance;
                    agent.avoidancePriority = enableAvoidance ? 50 : 0;*/
                }
            }
        }

        // 处理 AI 棋子
        if (bm.AIController?.pieces != null)
        {
            foreach (var piece in bm.AIController.pieces)
            {
                if (piece == null || piece.gameObject == movingPawn) continue;
                var agent = piece.gameObject.GetComponent<NavMeshAgent>();
                if (agent != null)
                {
                    agent.obstacleAvoidanceType = enableAvoidance
                        ? ObstacleAvoidanceType.LowQualityObstacleAvoidance
                        : ObstacleAvoidanceType.NoObstacleAvoidance;
                    agent.avoidancePriority = enableAvoidance ? 50 : 0;
                }
            }
        }
    }

    /*/// <summary>
    /// 【公共接口】正式请求移动（此处的计算直接使用最后确认的有效路径，防止漂移）
    /// </summary>
    public float ExecuteMove(GameObject pawnObject, UnityAction onMoveComplete = null)
    {
        if (pawnObject == null) return 0f;

        NavMeshAgent agent = pawnObject.GetComponent<NavMeshAgent>();
        if (agent == null) return 0f;

        BattleScene.Ins.BM.orderManager.OnUnitMoveStart(pawnObject.GetComponent<PieceController>());

        SetupMovementPriorities(pawnObject.gameObject); // 在正式移动前设置权重，确保避障行为正确
        this.agent = agent;
        this.onReachDestination = onMoveComplete;
        isTracking = true;
        // 直接走向最后一次预览成功的有效位置
        if (NavMesh.CalculatePath(agent.transform.position, lastValidPreviewPosition
                , NavMesh.AllAreas, tempPath))
        {
            agent.SetPath(tempPath);
            return CalculatePathLength(tempPath);
        }

        return 0f;
    }*/
    /// <summary>
    /// 【公共接口】正式请求移动
    /// </summary>
    /// <param name="pawnObject">要移动的棋子</param>
    /// <param name="onMoveComplete">完成后的回调</param>
    /// <param name="customTargetPosition">可选：AI或脚本直接指定的目的地。如果不传，则默认使用上一次鼠标预览的有效点</param>
    public float ExecuteMove(GameObject pawnObject, UnityAction onMoveComplete = null
        , Vector3? customTargetPosition = null)
    {
        if (pawnObject == null || isTracking) return 0f;
        var movingAgent = pawnObject.GetComponent<NavMeshAgent>();
        if (movingAgent == null) return 0f;
        Vector3 target = customTargetPosition ?? lastValidPreviewPosition;
        if (float.IsInfinity(target.x) || float.IsNaN(target.x)) return 0f;
        var movingPiece = pawnObject.GetComponent<PieceController>();
        if (movingPiece != null && movingPiece.isPlayerPiece && BattleScene.Ins.BM.Training != null &&
            (!BattleScene.Ins.BM.Training.AllowsAction(movingPiece, ActionType.Move) ||
             !BattleScene.Ins.BM.Training.AllowsMoveDestination(movingPiece, target))) return 0f;

        // 先确认完整路径，再切换导航状态，失败时不能留下“正在移动”的锁。
        tempPath ??= new NavMeshPath();
        var filter = new NavMeshQueryFilter { agentTypeID = movingAgent.agentTypeID, areaMask = movingAgent.areaMask };
        if (!NavMesh.CalculatePath(movingAgent.transform.position, target, filter, tempPath) ||
            tempPath.status != NavMeshPathStatus.PathComplete || tempPath.corners.Length < 2) return 0f;
        float length = CalculatePathLength(tempPath);
        SetupMovementPriorities(pawnObject);
        if (!movingAgent.isOnNavMesh || !movingAgent.SetPath(tempPath))
        {
            ResetPreviewState();
            return 0f;
        }
        BeginTracking(movingAgent, movingPiece, target, length, onMoveComplete);
        return length;
    }

    /// <summary>复核航线、支付一次移动及跨层费用并开始飞行，沿用普通移动锁和警戒事件。</summary>
    internal float ExecuteFlight(GameObject pawnObject, Vector3 landing, UnityAction onMoveComplete = null)
    {
        if (isTracking || pawnObject == null || !isActiveAndEnabled) return 0f;
        var movingAgent = pawnObject.GetComponent<NavMeshAgent>();
        var piece = pawnObject.GetComponent<PieceController>();
        var origin = pawnObject.transform.position;
        if (!BattleFlight.CanLaunch(piece, movingAgent, landing) || !piece.unitAttrCenter.CostFlight()) return 0f;
        // 付费触发的状态可能打断移动或改变场地，禁止带着过期落点起飞。
        if (pawnObject.transform.position != origin || !BattleFlight.CanLaunch(piece, movingAgent, landing)) return 0f;
        float height = Mathf.Max(origin.y, landing.y) + FlightClearance;
        var ascent = new Vector3(origin.x, height, origin.z);
        var descent = new Vector3(landing.x, height, landing.z);
        float length = height - origin.y + Vector3.Distance(ascent, descent) + height - landing.y;
        if (float.IsNaN(length) || float.IsInfinity(length)) return 0f;

        // 导航保留起点，避免飞行期间吸附到下方地板。到达后一次性切换到已验证的目标层。
        SetupMovementPriorities(pawnObject);
        movingAgent.ResetPath();
        flightUpdatePosition = movingAgent.updatePosition;
        movingAgent.updatePosition = false;
        flightPath = new[] { origin, ascent, descent, landing };
        flightSegment = 1;
        BattleScene.Ins.BM.cameraController?.SetFollow(piece.transform);
        BeginTracking(movingAgent, piece, landing, length, onMoveComplete);
        return length;
    }

    private void UpdateFlight()
    {
        var battle = BattleScene.Ins?.BM;
        if (battle == null || !battle.IsBattleRunning)
        {
            CancelFlight();
            return;
        }
        if (agent == null || !agent.isActiveAndEnabled || !agent.isOnNavMesh ||
            movementAudioPiece == null || movementAudioPiece.isDead || !movementAudioPiece.isActiveAndEnabled ||
            Time.time >= movementDeadline)
        {
            EndFlight(false);
            return;
        }
        // 升降段不按慢速支援单位的地面速度爬行，保留减速倍率，平移仍按导航速度。
        float speed = agent.speed;
        if (flightSegment != 2 && speed > 0f) speed *= Mathf.Max(1f, 20f / (speedBeforeSlow ?? speed));
        float step = speed * Time.deltaTime;
        movementAudioPiece.UpdateMovementAudio(step > 0f);
        if (step <= 0f) return;
        // 每帧最多走到当前拐点，避免低帧率下斜穿平台边缘。
        var position = Vector3.MoveTowards(agent.transform.position, flightPath[flightSegment], step);
        agent.transform.position = position;
        if (position != flightPath[flightSegment]) return;
        if (++flightSegment == flightPath.Length) EndFlight(true);
    }

    private void EndFlight(bool reached)
    {
        bool landed = reached && agent.Warp(flightPath[flightPath.Length - 1]);
        RestoreFlightPosition(landed);
        // 中断时不能把回到起点的纠正位移算作警戒穿越。
        if (!landed) BattleScene.Ins.BM.orderManager.CancelMovementTracking();
        FinishMovement(landed);
    }

    private void RestoreFlightPosition(bool landed)
    {
        if (agent != null)
        {
            // 击落时留在实际死亡位置，避免尸体和自爆结算被导航同步拉回起点。
            bool dead = movementAudioPiece != null && movementAudioPiece.isDead;
            if (dead) agent.enabled = false;
            Vector3 point = dead ? agent.transform.position : landed ? flightPath[flightPath.Length - 1] : flightPath[0];
            if (!landed && agent.isActiveAndEnabled && agent.isOnNavMesh) agent.Warp(point);
            agent.transform.position = point;
            agent.updatePosition = flightUpdatePosition;
        }
        flightPath = null;
    }

    private void CancelFlight()
    {
        // 退出战斗及禁用时只释放动作，不补发回调或反应。
        RestoreFlightPosition(false);
        BattleScene.Ins?.BM?.orderManager?.CancelMovementTracking();
        isTracking = false;
        onReachDestination = null;
        RestoreMoveSpeed();
        StopMovementAudio();
        HideEnemyMovePath();
        ResetPreviewState();
    }

    private void BeginTracking(NavMeshAgent movingAgent, PieceController movingPiece, Vector3 target,
        float length, UnityAction onMoveComplete)
    {
        agent = movingAgent;
        movementAudioPiece = movingPiece;
        if (movingPiece != null && movingPiece.unitAttrCenter.GetBuffStacks(BuffType.MoveSlow) != 0)
        {
            speedBeforeSlow = agent.speed;
            int penalty = Mathf.Clamp(BattleScene.Ins.BM.buffManager.moveSlowPercent, 0, 99);
            agent.speed *= (100 - penalty) / 100f;
        }
        onReachDestination = onMoveComplete;
        isTracking = true;
        if (movementAudioPiece is EnemyController enemy && enemy.isActived)
            DrawEnemyMovePath(flightPath ?? tempPath.corners, movingAgent.transform.position);
        else HideEnemyMovePath();
        BattleScene.Ins.BM.StartUndoableMove(movingPiece, target);
        movementDeadline = Time.time + Mathf.Max(3f, length / Mathf.Max(0.1f, agent.speed) * 3f + 2f);
        BattleScene.Ins.BM.orderManager.OnUnitMoveStart(movingPiece);
    }

    /*/// <summary>
    /// 【公共接口】重置预览状态（切换棋子或取消选中时调用）
    /// </summary>
    public void ResetPreviewState()
    {
        hasValidMovePreview = false;
        previewPawn = null;
        lastValidPreviewPosition = Vector3.positiveInfinity; // 设为一个无穷远的值，确保下次必定触发计算
        ClearPathLine();
    }*/

    public void ClearPathLine()
    {
        if (pathRenderer != null) pathRenderer.positionCount = 0;
    }

    /// <summary>
    /// 【新增公共接口】专治技能瞬移退回原点 Bug
    /// </summary>
    /// <param name="pawnObject">要瞬移的棋子</param>
    /// <param name="targetPosition">技能锁定的目标点（可能不精准）</param>
    /// <returns>是否成功定位并瞬移</returns>
    public bool TeleportPawnSuccess(GameObject pawnObject, Vector3 targetPosition)
    {
        if (pawnObject == null) return false;

        NavMeshAgent agent = pawnObject.GetComponent<NavMeshAgent>();

        // 1. 先关闭 Agent，防止它在此期间进行任何是非合法的坐标修正
        if (agent != null)
        {
            agent.enabled = false;
        }

        // 2. 核心：在目标点半径 2.0m 范围内，寻找最近的合法 NavMesh 烘焙表面点
        // 如果你的地图落差很大，可以把 2.0f 稍微放大
        NavMeshHit hit;
        Vector3 safePosition = targetPosition;

        if (NavMesh.SamplePosition(targetPosition, out hit, 2.0f, NavMesh.AllAreas))
        {
            // 找到了最近的合法网格点
            safePosition = hit.position;
        }
        else
        {
            // 如果方圆 2 米内连物理网格都没有，说明这个技能点选得太离谱（比如掉出地图外了）
            Debug.LogWarning($"[MoveManager] 瞬移目标点 {targetPosition} 附近没有合法的 NavMesh，强行矫正可能会出错！");
            // 容错：可以保持原样，或者返回 false 拒绝瞬移
        }

        // 3. 强行更改物理坐标
        pawnObject.transform.position = safePosition;

        // 4. 重新开启 Agent（内部会自动刷新它在 NavMesh 上的采样点）
        /*if (agent != null)
        {
            agent.enabled = true;
        }*/

        return true;
    }

    private void OnDestroy()
    {
        StopMovementAudio();
        if (pathMaterial != null) Destroy(pathMaterial);
    }

    private void OnDisable()
    {
        if (flightPath != null) { CancelFlight(); return; }
        RestoreMoveSpeed();
        StopMovementAudio();
        HideEnemyMovePath();
    }

    private void UpdateEnemyMovePath()
    {
        if (!(movementAudioPiece is EnemyController enemy) || enemy.isDead || !enemy.isActived ||
            agent.isStopped || !agent.hasPath)
        {
            HideEnemyMovePath();
            return;
        }
        if (agent.pathPending) return;
        if (agent.pathStatus != NavMeshPathStatus.PathComplete) { HideEnemyMovePath(); return; }
        DrawEnemyMovePath(agent.path.corners, agent.transform.position);
    }

    private void DrawEnemyMovePath(Vector3[] corners, Vector3 origin)
    {
        if (corners.Length < 2)
        {
            HideEnemyMovePath();
            return;
        }
        if (enemyMovePath == null)
        {
            enemyMovePath = BattleRangeStyle.CreateLine(transform, "EnemyMovePath", true);
            enemyMovePath.startColor = enemyMovePath.endColor = BattleRangeStyle.Attack;
        }
        enemyMovePath.gameObject.SetActive(true);
        enemyMovePath.positionCount = corners.Length;
        enemyMovePath.SetPosition(0, origin + Vector3.up * 0.08f);
        for (int i = 1; i < corners.Length; i++)
            enemyMovePath.SetPosition(i, corners[i] + Vector3.up * 0.08f);
    }

    private void HideEnemyMovePath()
    {
        if (enemyMovePath == null) return;
        enemyMovePath.positionCount = 0;
        enemyMovePath.gameObject.SetActive(false);
    }

    private void StopMovementAudio()
    {
        movementAudioPiece?.StopMovementAudio();
    }

    #region 内部辅助方法（计算长度与渲染）

    private float CalculatePathLength(NavMeshPath path)
    {
        if (path.status == NavMeshPathStatus.PathInvalid || path.corners.Length < 2) return 0f;

        float totalDistance = 0f;
        for (int i = 0; i < path.corners.Length - 1; i++)
        {
            totalDistance += Vector3.Distance(path.corners[i], path.corners[i + 1]);
        }

        return totalDistance;
    }

    private void DrawPath(NavMeshPath path)
    {
        if (pathRenderer == null || path.corners.Length < 2) return;

        pathRenderer.positionCount = path.corners.Length;
        for (int i = 0; i < path.corners.Length; i++)
        {
            pathRenderer.SetPosition(i, path.corners[i] + Vector3.up * 0.08f);
        }
    }

    #endregion
}

public static class NavMeshAgentExtensions
{
    public static float stoppingDestinationDistance(this NavMeshAgent agent)
    {
        // 健壮性处理：如果停止距离设置得太小，强制给一个极小的物理容错范围
        return agent.stoppingDistance == 0 ? 0.3f : agent.stoppingDistance;
    }
}
