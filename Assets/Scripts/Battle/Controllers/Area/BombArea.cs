using Sirenix.OdinInspector;
using UnityEngine;

/// <summary>地图下的轨道支援配置。队伍共用一个落点和冷却，不将舰炮写入个人技能或存档。</summary>
public class BombArea : InteractArea
{
    [SerializeField, LabelText("登地面主梯"), Tooltip("绑定后须先解除主梯上端迷雾。露天开场可留空，以本物体 Y 为地面。")]
    private LadderArea surfaceEntrance;
    [SerializeField, LabelText("轨道打击禁区"), Tooltip("拖入覆盖地板的 BoxCollider。可禁用碰撞组件以免挡路，停用物体则解除禁区。")]
    [ValidateInput(nameof(WithinZoneLimit), "预警圈最多支持 16 个禁区，请合并相邻区域。")]
    private BoxCollider[] noStrikeZones = System.Array.Empty<BoxCollider>();
    [Min(0)] public int coolDown = 2; // 从确认呼叫的标准轮开始计时
    [SerializeField, ReadOnly] private int currentCoolDown;
    [Header("爆炸技能数据")] public SkillPack bombSkillPack;

    private int requestRound = -1; // 标准轮只用于共享冷却。
    private PieceController caller;
    private bool requestedInBurst; // 同一人插入聚能时，保留普通回合的呼叫。
    private Vector3 impactPoint;
    private MeshRenderer marker;
    private Collider[] floors;
    private Material orbitalMaterial;
    private readonly Matrix4x4[] zoneMatrices = new Matrix4x4[16]; // 与 DeviceRange.shader 的禁区容量一致。

    internal int Remaining => currentCoolDown;

    private bool WithinZoneLimit(BoxCollider[] zones) => zones.Length <= zoneMatrices.Length;

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        var previous = Gizmos.matrix;
        var color = Gizmos.color;
        Gizmos.color = new Color(1f, .35f, .1f);
        foreach (var zone in noStrikeZones)
        {
            if (zone == null || !zone.gameObject.activeInHierarchy) continue;
            Gizmos.matrix = zone.transform.localToWorldMatrix;
            Gizmos.DrawWireCube(zone.center, zone.size);
        }
        Gizmos.matrix = previous;
        Gizmos.color = color;
    }
#endif

    private bool OnSurface(Vector3 point) =>
        surfaceEntrance == null ? point.y >= transform.position.y - 1f :
        surfaceEntrance.upPos != null && point.y >= surfaceEntrance.upPos.position.y - 1f &&
        (surfaceEntrance.upFogEffect == null || !surfaceEntrance.upFogEffect.activeSelf);

    /// <summary>按爆心或棋子脚下的实际露天地板判定，避免地下的大碰撞盒进入地面爆炸。</summary>
    internal bool CanStrike(Vector3 point)
    {
        if (!OnSurface(point)) return false;
        if (floors == null)
            floors = System.Array.ConvertAll(GameObject.FindGameObjectsWithTag("Ground"), o => o.GetComponent<Collider>());

        // 楼间空隙不能用施法者所在的无限平面补齐。
        var ray = new Ray(point + Vector3.up * .5f, Vector3.down);
        foreach (var floor in floors)
        {
            if (floor == null || !floor.enabled || !floor.gameObject.activeInHierarchy || floor.isTrigger ||
                floor.gameObject.scene != gameObject.scene || !floor.Raycast(ray, out var hit, 1f) || hit.normal.y < .5f) continue;
            foreach (var zone in noStrikeZones)
            {
                if (zone == null || !zone.gameObject.activeInHierarchy ||
                    zone.size.x <= 0 || zone.size.y <= 0 || zone.size.z <= 0) continue;
                var local = zone.transform.InverseTransformPoint(hit.point);
                if (new Bounds(zone.center, zone.size).Contains(local)) return false;
            }
            return true;
        }
        return false;
    }

    /// <summary>瞄准与预警共用本场独立材质，更新禁区不影响装置和普通技能。</summary>
    internal Material RangeMaterial
    {
        get
        {
            if (orbitalMaterial == null)
            {
                orbitalMaterial = new Material(Resources.Load<Material>("Battle/DeviceRange"));
                int count = SceneBattleDevice.CollectFloorData(gameObject.scene, out var xs, out var zs);
                orbitalMaterial.SetInt("_FloorCount", count);
                orbitalMaterial.SetVectorArray("_FloorX", xs);
                orbitalMaterial.SetVectorArray("_FloorZ", zs);
            }
            RefreshZones();
            return orbitalMaterial;
        }
    }

    private void RefreshZones()
    {
        int count = 0;
        foreach (var zone in noStrikeZones)
        {
            if (zone == null || !zone.gameObject.activeInHierarchy) continue;
            if (count == zoneMatrices.Length) break;
            // 归一化局部盒体，旋转、缩放和中心偏移与命中查询保持一致。
            var size = zone.size;
            if (size.x <= 0 || size.y <= 0 || size.z <= 0) continue;
            zoneMatrices[count++] = Matrix4x4.Scale(new Vector3(2 / size.x, 2 / size.y, 2 / size.z)) *
                Matrix4x4.Translate(-zone.center) * zone.transform.worldToLocalMatrix;
        }
        orbitalMaterial.SetInt("_NoStrikeCount", count);
        if (count > 0) orbitalMaterial.SetMatrixArray("_NoStrikeBoxes", zoneMatrices);
    }

    private void LateUpdate()
    {
        if (marker != null && marker.gameObject.activeSelf) RefreshZones();
    }

    internal bool Offers(PieceController piece) => isActiveAndEnabled && ableToTrigger &&
        bombSkillPack?.IsOrbitalStrike == true && piece != null && piece.isPlayerPiece &&
        BattleScene.Ins.BM.PlayerController.pieces.Contains(piece) && OnSurface(piece.transform.position);

    internal bool CanRequest(PieceController piece, SkillPack skill) =>
        skill == bombSkillPack && Offers(piece) && currentCoolDown == 0 && caller == null &&
        BattleScene.Ins.BM.CanControlPiece(piece) && piece.availableActions.Contains(ActionType.Skill) &&
        !piece.IsPerformingAction && BattleRelations.CanInitiateAttack(piece) &&
        piece.unitAttrCenter.GetBuffStacks(BuffType.Stun) == 0 &&
        ActionResourceCost.Query(piece, ActionType.Skill, skill).CanPay(piece.unitAttrCenter);

    /// <summary>兼容原场景的测试入口，只开始选点，取消不会扣费或占用共享冷却。</summary>
    [Button("测试轨道轰炸")]
    public override void TriggerAction(PieceController piece = null)
    {
        var battle = BattleScene.Ins?.BM;
        if (battle == null || battle.OrbitalSupport != this) return;
        if (piece == null) piece = battle.ActivePiece;
        if (CanRequest(piece, bombSkillPack)) piece.StartSkillAttack(bombSkillPack);
    }

    /// <summary>确认落点并完成支付后，单独登记呼叫者及其行动阶段，不占用个人延迟技能。</summary>
    internal void Schedule(PieceController piece, Vector3 point)
    {
        var battle = BattleScene.Ins.BM;
        battle.ClearMoveUndo();
        caller = piece;
        requestedInBurst = battle.PlayerController.isBursting;
        impactPoint = point;
        requestRound = battle.TunrNumber;
        currentCoolDown = Mathf.Max(0, coolDown);
        if (!bombSkillPack.isDelaySkill) { Resolve(battle); return; }
        // 沿用战斗范围盘，确认后保留真实半径的预警，直至落弹或重开。
        BattleRangeStyle.ShowDisc(ref marker, transform, point + Vector3.up * .08f,
            bombSkillPack.explodeRadius, BattleRangeStyle.Attack);
        marker.sharedMaterial = RangeMaterial;
        marker.sortingLayerName = "Piece";
        marker.sortingOrder = 106;
    }

    /// <summary>仅按已过标准轮刷新共享冷却，兼容旧场景的个人回合开始事件。</summary>
    public void OnTurnStart()
    {
        var battle = BattleScene.Ins?.BM;
        if (!isActiveAndEnabled || battle == null || requestRound < 0 || battle.TunrNumber <= requestRound) return;
        currentCoolDown = Mathf.Max(0, coolDown - (battle.TunrNumber - requestRound));
    }

    /// <summary>呼叫者结束对应的普通或聚能行动后立即落弹，其他人的交接不触发。</summary>
    internal void ResolveAtTurnEnd(BattleManager battle, PieceController actor)
    {
        if (caller == null || caller != actor || requestedInBurst != battle.PlayerController.isBursting) return;
        Resolve(battle);
    }

    private void Resolve(BattleManager battle)
    {
        var piece = caller;
        caller = null;
        HideMarker();
        if (!CanStrike(impactPoint)) return;
        // 支援已发出，即使呼叫者换层或倒地也在原地点重新查询范围。
        piece.PlayAudio(bombSkillPack);
        battle.ResolveDelayedImpact(piece, bombSkillPack.WithDeadCaster(), impactPoint, ActionType.OrbitalStrike);
    }

    private void HideMarker()
    {
        if (marker != null) marker.gameObject.SetActive(false);
    }

    internal void ResetSupport()
    {
        HideMarker();
        caller = null;
        requestRound = -1;
        currentCoolDown = 0;
    }

    private void OnDisable() => ResetSupport();

    private void OnDestroy()
    {
        if (orbitalMaterial != null) Destroy(orbitalMaterial);
    }
}
