using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Events;

public enum SceneDeviceKind { MobileCommandCenter, SentryTower, MedicalStation }

/// <summary>独立装置不参与胜负及掉落。只有带移动组件的指挥中心加入速度队列。</summary>
public sealed class SceneBattleDevice : PieceController
{
    public SceneDeviceKind kind;
    [Min(0)] public float radius = 10f;
    [Min(1)] public int health = 65;
    [Min(0)] public int kineticArmor = 10, thermalArmor = 10, sparkArmor;
    public string displayName = "移动指挥中心";
    [Header("本体待机与报警")]
    [SerializeField] private List<Sprite> hackedIdle, alarmStart, alarmIdle;
    [Header("范围待机")]
    [SerializeField] private Sprite[] auraFrames, hackedAuraFrames;
    [SerializeField] private Vector3 auraFrameArea = new(.5f, .5f, 1f); // 整组画面的归一化中心及直径。
    private SpriteRenderer aura;
    private float auraTime;
    private bool initialPlayerFaction; // 初始友方医疗站也使用普通序列。
    [Header("指挥中心")]
    [Min(0)] public float commandMoveRange; // 每回合支援距离，固定指挥节点保持为零。
    [Sirenix.OdinInspector.LabelText("允许跨层飞行"), Tooltip("仅移动指挥中心生效。跨层飞行按移动范围选点，额外消耗 1 AP。")]
    public bool canFlyBetweenFloors;
    internal bool HasCommandTurn => kind == SceneDeviceKind.MobileCommandCenter && commandMoveRange > 0 && Movement != null;
    internal bool SwitchedFaction => isPlayerPiece != initialPlayerFaction;
    /// <summary>目击接管还可维持的装置回合数，永久换边和未接管均为零。</summary>
    public int TakeoverTurnsRemaining { get; private set; }
    [Min(0)] public float speedBonus = 1f;
    [Min(1)] public float hitMultiplier = 1.2f;
    [Range(0, 100)] public int criticalBonus = 5;
    [Min(1)] public int focusRounds = 1;
    [Header("医疗站")]
    [Range(0, 1)] public float healFraction = .25f;
    [Min(1)] public int frailStacks = 3;
    public bool healInitialOccupants = true;
    [Header("警戒塔")]
    public bool alarmOnInitialOccupants;
    public bool restartBattleOnAlarm = true;
    public UnityEvent onAlarm = new();
    public bool IsInitialized { get; private set; }
    public bool AlarmRaised { get; private set; }
    public bool IsOperational => IsInitialized && isActiveAndEnabled && !isDead &&
        (BattleScene.Ins?.BM?.AppleTraining?.Owns(this) == true ||
         unitAttrCenter.GetBuffStacks(BuffType.ElectronicInterference) == 0 &&
         unitAttrCenter.GetBuffStacks(BuffType.Stun) == 0 && !MemeState.Paralyzed);
    public static readonly HashSet<SceneBattleDevice> Active = new();
    private readonly Dictionary<PieceController, Visit> visits = new();
    private static readonly Dictionary<PieceController, HealBudget> heals = new();
    internal MobileCommandMovement Movement { get; private set; }
    private CommandAura command; // 仅指挥类装置提供光环和集火。
    private static readonly HashSet<BattleManager> alarmBattles = new();
    private bool destroying;

    private sealed class Visit { public int Life; public bool Inside; public Vector3 Position; }
    private sealed class HealBudget { public int Life, Epoch, LastEpoch = -1; }

    private IEnumerator Start()
    {
        while (BattleScene.Ins?.BM == null) yield return null;
        InitializeDevice();
    }

    /// <summary>从本预制体配置初始化耐久与机械身体，不读取玩家存档或改写共享棋子库。</summary>
    public void InitializeDevice()
    {
        if (IsInitialized) return;
        if (kind == SceneDeviceKind.MobileCommandCenter)
        {
            if (!TryGetComponent(out command)) command = gameObject.AddComponent<CommandAura>();
            Movement = GetComponent<MobileCommandMovement>();
        }
        initialPlayerFaction = isPlayerPiece;
        isPlayerPiece = false;
        Init(null, new PieceData
        {
            pieceName = displayName, maxHealth = Mathf.Max(1, health), speed = HasCommandTurn ? 10 : 0,
            moveRange = HasCommandTurn ? commandMoveRange : 0,
            canFlyBetweenFloors = HasCommandTurn && canFlyBetweenFloors,
            // 指挥中心每轮仍只执行一次支援移动，预留飞行附加费用。
            maxMovePoint = HasCommandTurn ? Mathf.Max(1, GM.Ins.DM.gameConstSO.GetActionPointCost(ActionType.Move)) +
                (canFlyBetweenFloors ? UnitAttrCenter.FlightExtraCost : 0) : 0,
            memeBodyType = MemeBodyType.Mechanical,
            _armorDic = new Dictionary<DamageType, int> { [DamageType.Melee] = kineticArmor,
                [DamageType.Ranged] = thermalArmor, [DamageType.Electric] = sparkArmor }
        });
        isPlayerPiece = initialPlayerFaction;
        cantControl = true;
        ableMove = HasCommandTurn;
        Movement?.Initialize(this);
        IsInitialized = true;
        visits.Clear(); command?.ClearFocus(); AlarmRaised = false;
        Active.Add(this);
    }

    /// <summary>由速度调度器调用，跟随当前阵营，不能支援时直接交棒。</summary>
    internal void ExecuteCommandTurn(BattleManager battle)
    {
        if (HasCommandTurn) Movement.TakeTurn(battle);
    }

    // 将平面网格的每个三角形转成世界 XZ 到重心坐标的两行变换，保留二楼拐角内的空地。
    private static int BindFloorTriangles(MeshCollider surface, Vector4[] xs, Vector4[] zs, int start, int budget)
    {
        var mesh = surface.sharedMesh;
        if (!mesh.isReadable || mesh.subMeshCount != 1 || mesh.GetTopology(0) != MeshTopology.Triangles ||
            mesh.GetIndexCount(0) > budget * 3 || surface.bounds.size.y > .01f) return 0;

        var vertices = mesh.vertices;
        var indices = mesh.triangles;
        var t = surface.transform;
        int count = 0;
        for (int i = 0; i < indices.Length; i += 3)
        {
            var a = t.TransformPoint(vertices[indices[i]]);
            var b = t.TransformPoint(vertices[indices[i + 1]]) - a;
            var c = t.TransformPoint(vertices[indices[i + 2]]) - a;
            float det = b.x * c.z - b.z * c.x;
            if (Mathf.Abs(det) < .00001f) continue;
            xs[start + count] = new Vector4(c.z / det, -c.x / det, (c.x * a.z - c.z * a.x) / det, a.y);
            zs[start + count] = new Vector4(-b.z / det, b.x / det, (b.z * a.x - b.x * a.z) / det, 1);
            count++;
        }
        return count;
    }

    /// <summary>为装置范围绑定静态地板和排序，保留楼层边界与上层遮挡。</summary>
    internal static void BindAuraFloors(Renderer aura, Material material = null)
    {
        // 范围覆盖 Piece/100 棋子，深度不受三维墙体截断；上层地板和迷雾仍遮挡范围。
        aura.sortingLayerName = "Piece";
        aura.sortingOrder = 110;
        aura.sharedMaterial = material != null ? material : Resources.Load<Material>("Battle/DeviceAura");
        int count = CollectFloorData(aura.gameObject.scene, out var xs, out var zs);
        var block = new MaterialPropertyBlock();
        aura.GetPropertyBlock(block);
        block.SetInt("_FloorCount", count);
        block.SetVectorArray("_FloorX", xs);
        block.SetVectorArray("_FloorZ", zs);
        aura.SetPropertyBlock(block);
    }

    /// <summary>装置与轨道支援共用静态地板轮廓，保留高台的凹角和地板旋转。</summary>
    internal static int CollectFloorData(UnityEngine.SceneManagement.Scene scene, out Vector4[] xs, out Vector4[] zs)
    {
        // 地板为静态场景配置，只在创建范围层时读取一次，移动和换帧共用。
        const int capacity = 16; // 与 DeviceAuraFloors.cginc 的地板数组一致。
        xs = new Vector4[capacity];
        zs = new Vector4[capacity];
        int count = 0;
        var floors = GameObject.FindGameObjectsWithTag("Ground");
        int spare = capacity - floors.Length; // 先为其它地板各留一个矩形槽。
        foreach (var floor in floors)
        {
            if (floor.scene != scene || !floor.TryGetComponent<Collider>(out var surface) ||
                !surface.enabled || surface.isTrigger || Mathf.Abs(floor.transform.up.y) < .999f) continue;
            Bounds bounds;
            if (surface is BoxCollider box) bounds = new Bounds(box.center, box.size);
            else if (surface is MeshCollider mesh && mesh.sharedMesh != null)
            {
                int triangles = BindFloorTriangles(mesh, xs, zs, count, spare + 1);
                if (triangles > 0)
                {
                    count += triangles;
                    spare -= triangles - 1;
                    continue;
                }
                bounds = mesh.sharedMesh.bounds;
            }
            else continue;
            if (bounds.extents.x <= 0 || bounds.extents.z <= 0) continue;
            // 槽位不足时放弃本次裁剪，避免只绑定半张地图而误截断范围。
            if (count == capacity) { count = 0; break; }

            // 将旋转地板的局部边界归一化，避免世界包围盒把平台边角外的空地算进去。
            var local = floor.transform.worldToLocalMatrix;
            xs[count] = new Vector4(local.m00, local.m02, local.m03 - bounds.center.x, 0) / bounds.extents.x;
            xs[count].w = surface.bounds.max.y;
            zs[count] = new Vector4(local.m20, local.m22, local.m23 - bounds.center.z, 0) / bounds.extents.z;
            count++;
        }
        return count;
    }

    private void UpdateAura(bool inBattle, float delta)
    {
        var frames = isPlayerPiece != initialPlayerFaction ? hackedAuraFrames : auraFrames;
        if (!inBattle || frames == null || frames.Length == 0 || !IsOperational || destroying ||
            !(radius > 0) || float.IsInfinity(radius) || auraFrameArea.z <= 0)
        {
            if (aura != null) aura.enabled = false;
            return;
        }

        auraTime = (auraTime + delta) % (frames.Length / 10f);
        var frame = frames[Mathf.FloorToInt(auraTime * 10) % frames.Length];
        if (frame == null)
        {
            if (aura != null) aura.enabled = false;
            return;
        }
        if (aura == null)
        {
            var layer = new GameObject("DeviceAura");
            layer.transform.SetParent(transform, false);
            aura = layer.AddComponent<SpriteRenderer>();
            aura.color = new Color(1f, 1f, 1f, .65f);
            BindAuraFloors(aura);
        }

        // 按序列统一的可见直径铺在脚下，抵消各帧轴心和装置缩放。
        aura.sprite = frame;
        var plane = aura.transform;
        plane.rotation = Quaternion.Euler(90, 0, 0);
        float unit = 2f * radius / (frame.rect.width * auraFrameArea.z);
        var offset = frame.pivot - Vector2.Scale(frame.rect.size, (Vector2)auraFrameArea);
        plane.position = transform.position + new Vector3(offset.x * unit, .04f, offset.y * unit);
        float scale = frame.pixelsPerUnit * unit;
        plane.localScale = new Vector3(scale / Mathf.Max(.0001f, Mathf.Abs(transform.lossyScale.x)),
            scale / Mathf.Max(.0001f, Mathf.Abs(transform.lossyScale.z)), 1);
        aura.enabled = true;
    }

    internal bool CanAimAtDevice => IsInitialized && !destroying;

    private void LateUpdate()
    {
        // 装置独立处理 LateUpdate，暂停和非行动阶段也需同步底圈显隐及阵营。
        if (IsInitialized) RefreshOutline();
        var battle = BattleScene.Ins?.BM;
        // 固定节点、移动指挥中心与杜伯安使用独立指挥层，避免叠播医疗站的通用范围层。
        if (kind == SceneDeviceKind.MedicalStation)
        {
            bool running = battle != null && battle.SpeedTurnsActive;
            UpdateAura(running, running && !BattleScene.Ins.TM.IsPaused ? Time.deltaTime : 0);
        }
        if (!IsInitialized || isDead || battle == null || !battle.SpeedTurnsActive ||
            BattleScene.Ins.TM.IsPaused || GM.Ins.IsTransitioning) return;
        Active.Add(this);
        var pieces = battle.SpeedParticipants();
        foreach (var piece in pieces)
        {
            if (piece is SceneBattleDevice || piece == null) continue;
            bool inside = Contains(piece.transform.position);
            bool first = !visits.TryGetValue(piece, out var visit) || visit.Life != piece.BattleLifeVersion;
            bool entered = first ? inside : !visit.Inside &&
                (inside || CrossesRange(visit.Position, piece.transform.position));
            visits[piece] = new Visit { Life = piece.BattleLifeVersion, Inside = inside, Position = piece.transform.position };
            bool trainingGuard = battle.AppleTraining != null && battle.AppleTraining.Owns(this);
            if (!entered || (!trainingGuard && !IsOperational)) continue;
            if (kind == SceneDeviceKind.SentryTower && BattleRelations.CanAttack(this, piece) &&
                (!first || alarmOnInitialOccupants)) RaiseAlarm();
            if (kind == SceneDeviceKind.MedicalStation)
            {
                if (BattleRelations.CanSupport(this, piece) && (!first || healInitialOccupants)) HealOnce(piece, true);
                else if (BattleRelations.CanAttack(this, piece)) ApplyFrail(piece, battle);
            }
        }
        foreach (var stale in visits.Keys.Where(p => p == null || !pieces.Contains(p)).ToArray()) visits.Remove(stale);
    }

    public bool Contains(Vector3 point) => radius >= 0 && !float.IsNaN(radius) && !float.IsInfinity(radius) &&
        (point - transform.position).sqrMagnitude <= radius * radius;

    /// <summary>检定成功且攻击结算后，只有仍存活的初始敌方装置可被临时接管。</summary>
    internal bool TryTakeOver(int turns)
    {
        if (turns <= 0 || initialPlayerFaction || isPlayerPiece || !SetFaction(true)) return false;
        TakeoverTurnsRemaining = turns;
        return true;
    }

    /// <summary>固定装置由标准轮、移动中心由自身普通回合各自结算一次。</summary>
    internal void AdvanceTakeoverTurn()
    {
        if (TakeoverTurnsRemaining <= 0 || !isActiveAndEnabled || isDead || destroying) return;
        if (--TakeoverTurnsRemaining == 0) SetFaction(initialPlayerFaction);
    }

    /// <summary>显式换边会取消旧接管计时。实际变更时清除集火和范围记录，并返回 true。</summary>
    public bool SetFaction(bool playerFaction)
    {
        if (!IsInitialized || !isActiveAndEnabled || isDead || destroying) return false;
        TakeoverTurnsRemaining = 0;
        if (isPlayerPiece == playerFaction) return false;
        isPlayerPiece = playerFaction;
        RefreshDeviceIdle();
        command?.ClearFocus();
        visits.Clear();
        return true;
    }

    private bool CrossesRange(Vector3 from, Vector3 to)
    {
        Vector3 delta = to - from;
        float t = delta.sqrMagnitude > .00001f ? Mathf.Clamp01(Vector3.Dot(transform.position - from, delta) / delta.sqrMagnitude) : 0;
        return Contains(from + delta * t);
    }

    private bool Supports(PieceController target) => IsOperational && target != null && !target.isDead &&
        gameObject.scene == target.gameObject.scene && BattleRelations.CanSupport(this, target) && Contains(target.transform.position);

    /// <summary>同类装置不叠加，实时读取最强来源；离开、摧毁或电子干扰后不残留属性写入。</summary>
    public static float SpeedBonus(PieceController target) => CommandAura.SpeedBonus(target);
    public static float HitMultiplier(PieceController target) => CommandAura.HitMultiplier(target);
    public static int CriticalBonus(PieceController target) => CommandAura.CriticalBonus(target);

    /// <summary>正式技能效果完成后通知一次；电子干扰先落地，摧毁指挥中心不产生集火。</summary>
    public void NotifySkillHit(PieceController attacker, SkillPack skill)
    {
        var battle = BattleScene.Ins?.BM;
        if (!IsInitialized || attacker == null || battle == null || skill?.attackPacks?.Count == 0 ||
            !BattleRelations.CanAttack(attacker, this)) return;
        if (battle.AppleTraining != null && battle.AppleTraining.Owns(this))
        { RaiseAlarm(); return; }
        command?.NotifyHit(attacker, battle);
        if (kind == SceneDeviceKind.SentryTower && unitAttrCenter.GetBuffStacks(BuffType.ElectronicInterference) == 0 &&
            unitAttrCenter.GetBuffStacks(BuffType.Stun) == 0 && !MemeState.Paralyzed) RaiseAlarm();
    }

    /// <summary>覆盖内同阵营敌人下个标准轮优先选择最近一次攻击者；死亡、复用、停机或轮次到期失效。</summary>
    public static PieceController FocusTarget(EnemyController enemy) => CommandAura.FocusTarget(enemy);

    private static HealBudget Budget(PieceController target)
    {
        if (!heals.TryGetValue(target, out var budget) || budget.Life != target.BattleLifeVersion)
            heals[target] = budget = new HealBudget { Life = target.BattleLifeVersion };
        return budget;
    }

    private void HealOnce(PieceController target, bool passedRange = false)
    {
        var source = Active.Where(d => d != null && d.kind == SceneDeviceKind.MedicalStation &&
            (d.Supports(target) || passedRange && d == this && d.IsOperational && !target.isDead &&
             d.gameObject.scene == target.gameObject.scene && BattleRelations.CanSupport(d, target)))
            .OrderByDescending(d => d.healFraction).FirstOrDefault();
        if (source == null) return;
        var budget = Budget(target);
        if (budget.LastEpoch == budget.Epoch) return;
        budget.LastEpoch = budget.Epoch;
        target.unitAttrCenter.Heal(Mathf.CeilToInt(target.unitAttrCenter.MaxHealth * Mathf.Clamp01(source.healFraction)));
    }

    private void ApplyFrail(PieceController target, BattleManager battle)
    {
        int current = target.unitAttrCenter.GetBuffStacks(BuffType.Frail);
        if (current >= 0 && current < frailStacks) battle.buffManager.AddBuff(target.unitAttrCenter, BuffType.Frail, frailStacks - current, caster: this, source: "场景装置");
    }

    /// <summary>仅普通棋子回合调用；同一角色每回合各医疗站共享一次治疗额度，聚能不另算回合。</summary>
    public static void OnNormalTurnStart(PieceController target, BattleManager battle)
    {
        if (Active.Count == 0) return;
        Budget(target).Epoch++;
        foreach (var device in Active.ToArray())
        {
            if (device == null || !device.IsOperational || device.kind != SceneDeviceKind.MedicalStation ||
                device.gameObject.scene != target.gameObject.scene || !device.Contains(target.transform.position)) continue;
            if (BattleRelations.CanSupport(device, target)) device.HealOnce(target);
            else if (BattleRelations.CanAttack(device, target)) device.ApplyFrail(target, battle);
        }
    }

    /// <summary>静态装置在标准轮更替时结算状态，移动中心已在个人回合结算。</summary>
    public static void OnWorldRound(BattleManager battle)
    {
        foreach (var device in Active.ToArray())
        {
            if (device == null || device.HasCommandTurn || !device.IsInitialized || device.isDead || device.gameObject.scene != battle.gameObject.scene) continue;
            battle.buffManager.ProcessBuffs(device.unitAttrCenter);
            battle.buffManager.ProcessBuffDurations(device.unitAttrCenter);
            device.AdvanceTakeoverTurn();
        }
    }

    private void RefreshDeviceIdle(bool startAlarm = false)
    {
        if (isDead || destroying) return;
        var idle = isPlayerPiece != initialPlayerFaction ? hackedIdle : null;
        pieceDisplay?.SetStateIdle(AlarmRaised ? alarmIdle : idle, startAlarm ? alarmStart : null);
    }

    private void PresentAlarm()
    {
        AlarmRaised = true;
        RefreshDeviceIdle(true);
        onAlarm.Invoke();
    }

    private void RaiseAlarm()
    {
        var battle = BattleScene.Ins?.BM;
        if (battle != null && battle.AppleTraining != null && battle.AppleTraining.Owns(this))
        {
            if (battle.AppleTraining.TryRaiseAlarm(this)) PresentAlarm();
            return;
        }
        if (AlarmRaised || battle == null || battle.PlayerController.isBursting || GM.Ins.IsTransitioning ||
            unitAttrCenter.GetBuffStacks(BuffType.ElectronicInterference) != 0 ||
            !alarmBattles.Add(battle)) return;
        PresentAlarm();
        if (restartBattleOnAlarm) StartCoroutine(RestartAfterAction(battle));
        else alarmBattles.Remove(battle);
    }

    private IEnumerator RestartAfterAction(BattleManager battle)
    {
        yield return null;
        while (battle != null && battle.SpeedTurnsActive && (battle.HasCombatPresentation || battle.moveManager.IsMoving)) yield return null;
        if (battle != null && battle.SpeedTurnsActive && !GM.Ins.IsTransitioning && !GM.Ins.RestartBattleFromDeviceAlarm())
        { AlarmRaised = false; RefreshDeviceIdle(); alarmBattles.Remove(battle); Debug.LogWarning("警戒塔无法重置：当前没有有效战斗会话。", this); }
    }

    /// <summary>保存本关装置访问与报警状态，恢复不重发进入、治疗或报警事件。</summary>
    internal Action CaptureDeviceTurnState()
    {
        bool raised = AlarmRaised, dying = destroying;
        int remaining = TakeoverTurnsRemaining; // 阵营由棋子快照恢复，装置只补回倒计时。
        var savedVisits = visits.ToDictionary(p => p.Key, p => new Visit { Life = p.Value.Life, Inside = p.Value.Inside, Position = p.Value.Position });
        return () =>
        {
            AlarmRaised = raised; destroying = dying; visits.Clear();
            TakeoverTurnsRemaining = remaining;
            RefreshDeviceIdle();
            foreach (var pair in savedVisits) visits.Add(pair.Key, new Visit { Life = pair.Value.Life, Inside = pair.Value.Inside, Position = pair.Value.Position });
            if (isActiveAndEnabled) Active.Add(this);
        };
    }

    public override void Hurt() => pieceDisplay?.ChangeDisplayState(PieceDisplayState.Hit, !isDead);

    /// <summary>装置立即失去覆盖与碰撞，不触发棋子胜负、奖励或掉落；保留对象以完成报警回调。</summary>
    public override void Dead()
    {
        if (destroying) return;
        destroying = true; command?.ClearFocus();
        TakeoverTurnsRemaining = 0;
        Movement?.StopNavigation();
        foreach (var collider in GetComponentsInChildren<Collider>()) collider.enabled = false;
        if (!BattleScene.Ins.BM.TryDeferBurstEffect(this, CompleteDestruction)) CompleteDestruction();
    }

    private void CompleteDestruction()
    {
        foreach (var renderer in GetComponentsInChildren<Renderer>()) renderer.enabled = false;
        // 停止装置作用后保留精灵渲染，死亡序列播完再隐藏。
        if (pieceDisplay != null && pieceDisplay.pieceSpriteRenderer != null &&
            pieceDisplay.deathSprites != null && pieceDisplay.deathSprites.Count > 0)
        {
            var spriteRenderer = pieceDisplay.pieceSpriteRenderer;
            spriteRenderer.enabled = true;
            pieceDisplay.ChangeDisplayState(PieceDisplayState.Death, finish: () =>
            {
                if (spriteRenderer != null) spriteRenderer.enabled = false;
            });
        }
        OnDead?.Invoke();
    }

    protected override void OnDisable()
    {
        if (aura != null) aura.enabled = false;
        base.OnDisable(); Active.Remove(this); command?.ClearFocus(); visits.Clear();
        if (Active.Count == 0) { heals.Clear(); alarmBattles.Clear(); }
    }

    private void OnDrawGizmosSelected()
    { Gizmos.color = kind == SceneDeviceKind.MedicalStation ? Color.green : kind == SceneDeviceKind.SentryTower ? Color.red : Color.cyan; Gizmos.DrawWireSphere(transform.position, Mathf.Max(0, radius)); }
}
