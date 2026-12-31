using System.Collections.Generic;
using UnityEngine;


public partial class RangeUI : MonoBehaviour
{
    [Header("范围线宽（世界单位）")]
    [SerializeField, Min(0.01f)] private float moveRangeLineWidth = 0.135f; // 原0.045的三倍。
    [SerializeField, Min(0.01f)] private float skillRangeLineWidth = GameConst.SkillAimLineWidth * 3f; // 原0.09的三倍。

    public GameObject circle;
    public GameObject moveIcon;
    public GameObject moveStart;
    public SpriteRenderer moveLine;
    public GameObject attackCircle;
    public GameObject attackIcon;
    public GameObject skillIcon;
    public GameObject skillCircle;
    public GameObject grenadeCircle; // 爆炸范围圈
    public GameObject highlightCircle;
    public GameObject selectCircle;
    public GameObject fanRoot; // 扇形范围根节点
    public UnityEngine.UI.Image fanCircle; // 扇形范围圈
    public GameObject fanLine1;
    public GameObject fanLine2;
    public Transform fanPos;

    [Header("Arc Settings")] [SerializeField]
    private GameObject arcRoot;

    [SerializeField] private UnityEngine.UI.Image arcOuter; // 外圆环
    [SerializeField] private UnityEngine.UI.Image arcInnerMask; // 内圆覆盖（实现宽度）
    [SerializeField] private RectTransform arcLine1; // 边线1

    [SerializeField] private RectTransform arcLine2; // 边线2

    //private float circleRadiusFactor = 1f / 11f / 1.6f; // 基础缩放系数（对应正圆图片的原始尺寸）
    private bool _isShowMoveIcon = false;
    private bool moveDestinationHasCover;

    private float circleRadius = 1f / 11f / 1.8f;
    private float _curRange;

    private List<PieceController> _curTargets = new();
    /// <summary>确认行动前重新查询当前目标，避免死亡或离场单位沿用旧高亮快照。</summary>
    public List<PieceController> GetCurTargets { get { RefreshTargets(); return _curTargets; } }
    /// <summary>当前选中顺序的只读快照入口；目标回调中读取不会递归触发范围刷新。</summary>
    public IReadOnlyList<PieceController> PreviewTargets => _curTargets;
    /// <summary>当前瞄准技能；关闭范围时为 null，供只读战果提示使用。</summary>
    public SkillPack PreviewSkill => _curSkillPack;
    private SkillPack _curSkillPack;
    private bool aimTooltipShown;
    private bool missingOrbitalGround; // 悬空时清掉上一个落点，不能沿用旧准星确认。
    private PieceController aimedAnchor; // 单体锁定的装置或爆炸物不能被附近棋子替换。

    private static bool HasFreeAim(SkillPack skill) => skill != null &&
        (skill.target == SkillTarget.Area || skill.rangeType == RangeType.Fan ||
         skill.rangeType == RangeType.Arc || skill.rangeType == RangeType.Grenade);

    public bool isPlayerRange = false;

    private PieceController _owner;

    private void Awake()
    {
        // 从上一级组件获取控制器引用
        if (_owner == null) _owner = GetComponentInParent<PieceController>();
        PreparePresentation();
    }

    public void ShowCircleRange(float radius)
    {
        CloseRange();
        circle.SetActive(true);
        circle.transform.localScale = radius * circleRadius * Vector3.one;
        _curRange = radius;
        DrawRangePresentation();
    }

    public void ShowCircleRange(Vector3 position, float radius)
    {
        CloseRange();
        circle.SetActive(true);
        transform.position =
            new Vector3(position.x, position.y + 0.1f, position.z);
        circle.transform.localScale = radius * circleRadius * Vector3.one;
        _curRange = radius;
        DrawRangePresentation();
    }

    public void ShowAttackRange(float radius)
    {
        CloseRange();
        attackCircle.SetActive(true);
        attackCircle.transform.localScale = radius * circleRadius * Vector3.one;
        attackIcon.SetActive(true);
        _curRange = radius;
        DrawRangePresentation();
    }

    /// <summary>只显示检查用圆环，不启用准星、技能选点或目标高亮。</summary>
    public void ShowInspectionRange(Vector3 position, float radius)
    {
        CloseRange();
        transform.position = new Vector3(position.x, position.y + 0.1f, position.z);
        attackCircle.SetActive(true);
        attackCircle.transform.localScale = radius * circleRadius * Vector3.one;
        _curRange = radius;
        DrawRangePresentation();
    }

    public void ShowSkillRange(SkillPack skillPack)
    {
        CloseRange();
        if (skillPack == null) return;
        _curSkillPack = skillPack;
        _curRange = skillPack.rangeValue;
        _selectionPosition = _owner != null ? _owner.transform.position : transform.position;
        skillIcon.SetActive(skillPack.target != SkillTarget.Self && skillPack.rangeType != RangeType.Nova);
        if (skillPack.rangeType == RangeType.Grenade) grenadeCircle.SetActive(true);
        if (skillPack.rangeType == RangeType.Fan) ShowFan();
        if (skillPack.rangeType == RangeType.Arc) arcRoot.SetActive(true);
        SetSelectionPosition(_selectionPosition);
        if (isPlayerRange && _owner != null && _owner.IsUsingSkill && HasFreeAim(skillPack))
        {
            var tooltip = BattleScene.Ins?.UM?.skillTooltipUI;
            if (tooltip != null) { tooltip.ShowTooltip(skillPack, _owner, true); aimTooltipShown = true; }
        }
    }

    public void CloseRange()
    {
        if (aimTooltipShown) BattleScene.Ins?.UM?.skillTooltipUI?.HideTooltip();
        aimTooltipShown = false;
        ApplyTargets(new List<PieceController>());
        if (_curSkillPack?.IsOrbitalStrike == true) SetRangeMaterial(Resources.Load<Material>("Battle/Indicator"));
        _curSkillPack = null;
        aimedAnchor = null;
        circle.SetActive(false);
        //moveIcon.SetActive(false);
        ShowMoveIcon(false);
        attackCircle.SetActive(false);
        attackIcon.SetActive(false);
        skillIcon.SetActive(false);
        skillCircle.SetActive(false);
        grenadeCircle.SetActive(false);
        highlightCircle.SetActive(false);
        fanRoot.SetActive(false);
        arcRoot.SetActive(false);
        ShowSelect(false);
        HideRangePresentation();
    }


    public void ShowMoveIcon(bool option)
    {
        _isShowMoveIcon = option;
        if (!option) moveDestinationHasCover = false;
        moveIcon.SetActive(option);
        if (destinationMarker != null) destinationMarker.gameObject.SetActive(option);
        //moveStart.SetActive(option);
        //moveLine.gameObject.SetActive(option);
    }

    public void UpdateMove(Vector3 pos)
    {
        moveIcon.transform.position = pos + Vector3.up * SurfaceOffset;
        DrawDestinationMarker(pos);
    }

    /// <summary>仅在已验证可达的移动落点使用方向性掩体光标；隐藏移动图标时自动清除状态。</summary>
    public void SetMoveDestinationCover(bool hasCover) => moveDestinationHasCover = hasCover;

    /// <summary>将范围绑定到单位，供玩家输入和 AI 共用。</summary>
    public void Bind(PieceController owner)
    {
        _owner = owner;
        isPlayerRange = owner != null && owner.isPlayerPiece;
        Tint(selectCircle, isPlayerRange ? BattleRangeStyle.Move : BattleRangeStyle.Attack);
    }

    public void Update() => RefreshPointerAim();

    /// <summary>悬停和左键确认均读取当前指针，避免点击早于本帧的范围更新。</summary>
    internal void RefreshPointerAim()
    {
        if (BattleScene.Ins != null && BattleScene.Ins.TM != null && BattleScene.Ins.TM.IsPaused) return;
        if (!isPlayerRange || _curSkillPack == null || _owner == null || _owner.IsPerformingAction ||
            (!_owner.IsUsingSkill && !_owner.isUsingOrder) || Camera.main == null) return;
        Ray ray = Camera.main.ScreenPointToRay(Input.mousePosition);
        bool freeAim = HasFreeAim(_curSkillPack) && Application.isFocused &&
            (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl));
        AimAtPointer(ray, freeAim);
    }

    private void AimAtPointer(Ray ray, bool freeAim)
    {
        var hits = Physics.RaycastAll(ray, Mathf.Infinity, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        bool single = !freeAim && _curSkillPack.target == SkillTarget.Enemy;
        RaycastHit? ground = null;
        PieceController direct = null;
        foreach (var hit in hits)
        {
            if (hit.collider.CompareTag("Ground")) { ground = hit; break; }
            if (freeAim || direct != null) continue;
            var piece = hit.collider.GetComponentInParent<PieceController>();
            if (piece != null && piece != _owner) direct = piece;
        }
        var target = single ? PieceController.PickTarget(ray, ground, direct, _owner, _curSkillPack) : direct;
        if (target != null)
        {
            if (single && target.HasAimAnchor) AimAtAnchor(target);
            else SetSelectionPosition(target.transform.position);
            return;
        }
        if (ground.HasValue) { SetSelectionPosition(ground.Value.point); return; }
        if (_curSkillPack.IsOrbitalStrike)
        {
            missingOrbitalGround = true;
            RefreshTargets();
            DrawRangePresentation();
            return;
        }
        Plane groundPlane = new Plane(Vector3.up, _owner.transform.position);
        if (groundPlane.Raycast(ray, out float enter)) SetSelectionPosition(ray.GetPoint(enter));
    }

    private void AimAtAnchor(PieceController target)
    {
        // 扇形、弧形和延迟落点保留形状查询，只有即时单体攻击绑定所点击的装置或爆炸物。
        if (_curSkillPack.isDelaySkill || _curSkillPack.rangeType is not (RangeType.Circle or RangeType.Grenade))
        {
            SetSelectionPosition(target.transform.position);
            return;
        }
        target.TryAim(_owner, _curSkillPack, out var point);
        SetSelectionPosition(point, target);
    }

    /// <summary>鼠标或 AI 指定同一套世界坐标输入，同时更新形状和目标高亮。</summary>
    public void SetSelectionPosition(Vector3 position) => SetSelectionPosition(position, null);

    private void SetSelectionPosition(Vector3 position, PieceController target)
    {
        missingOrbitalGround = false;
        aimedAnchor = target;
        if (_owner == null) return;
        Vector3 origin = _owner.transform.position;
        _curRange = _curSkillPack != null ? BattleRangeRules.CastRange(_owner, _curSkillPack, position) : _curRange;
        _selectionPosition = _curSkillPack != null ? BattleRangeRules.ClampPosition(_owner, _curSkillPack, position)
            : SkillTargeting.ClampPosition(origin, position, _curRange);
        Vector3 iconPosition = _selectionPosition + Vector3.up * SurfaceOffset;
        if (attackIcon.activeSelf) attackIcon.transform.position = iconPosition;
        skillIcon.transform.position = iconPosition;
        if (grenadeCircle.activeSelf) grenadeCircle.transform.position = iconPosition;
        Vector3 direction = position - origin;
        direction.y = 0;
        if (direction.sqrMagnitude < 0.0001f) direction = _owner.transform.forward;
        if (direction.sqrMagnitude > 0.0001f)
        {
            Quaternion rotation = Quaternion.LookRotation(direction, Vector3.up);
            if (fanRoot.activeSelf) fanRoot.transform.rotation = rotation;
            if (arcRoot.activeSelf) arcRoot.transform.rotation = rotation;
        }
        RefreshTargets();
        DrawRangePresentation();
    }

    /// <summary>显式目标类型入口，例如 SkillTarget.Ally 或 SkillTarget.AllyBody。</summary>
    public void ShowSkillRange(SkillPack skillPack, SkillTarget targetType)
    {
        ShowSkillRange(skillPack?.WithTarget(targetType));
    }

    public void ShowPreview(PieceController owner, SkillPack skill, Vector3 position)
    {
        Bind(owner);
        ShowSkillRange(skill);
        SetSelectionPosition(position);
    }

    private Vector3 _selectionPosition;
    /// <summary>正式选点不包含图形的离地偏移；自身和 Nova 始终使用施法者位置。</summary>
    public Vector3 SelectionPosition => _owner != null && _curSkillPack != null &&
        (_curSkillPack.target == SkillTarget.Self || _curSkillPack.rangeType == RangeType.Nova)
            ? _owner.transform.position : _selectionPosition;

    private void ApplyTargets(List<PieceController> newTargets)
    {
        var previous = _curTargets;
        _curTargets = newTargets;
        foreach (var piece in previous)
            if (piece != null && !newTargets.Contains(piece)) piece.ShowHighlight(false);
        foreach (var piece in newTargets)
        {
            piece.ShowHighlight(true);
            // 共享护盾耐久和目标顺序可能变化，即使目标未变也刷新只读伤害预览。
            piece.OnBeTarget(_owner, _curSkillPack);
        }
    }

    private void OnDisable()
    {
        CloseRange();
    }

    public void ShowHighlight(bool option)
    {
        highlightCircle.SetActive(option);
    }

    public Vector3 GetAtkPos()
    {
        if (attackIcon.activeInHierarchy)
        {
            return attackIcon.transform.position;
        }

        return Vector3.zero;
    }

    public Transform GetSkillTransform()
    {
        if (_curSkillPack != null)
        {
            if (_curSkillPack.target == SkillTarget.Self || _curSkillPack.rangeType == RangeType.Nova)
                return _owner != null ? _owner.transform : transform;
            if (_curSkillPack.rangeType == RangeType.Arc) return skillIcon.transform;
        }
        if (grenadeCircle.activeInHierarchy)
        {
            return grenadeCircle.transform;
        }
        else if (skillIcon.activeInHierarchy)
        {
            return skillIcon.transform;
        }
        else if (fanRoot.activeInHierarchy)
        {
            if (fanPos != null) return fanPos;
        }

        return null;
    }

    public void ShowSelect(bool option)
    {
        selectCircle.SetActive(option);
    }

    private void ShowFan()
    {
        fanRoot.SetActive(true);
    }

    /// <summary>显示警戒指令范围。</summary>
    public void ShowOrderRange(OrderProfile orderProfile)
    {
        CloseRange();
        _curRange = orderProfile.sectorRadius;
        _owner.isUsingOrder = true;
        float r = orderProfile.sectorRadius;
        float angle = orderProfile.sectorAngleDeg;
        ShowFan();
        _curSkillPack = new SkillPack()
        {
            target = SkillTarget.EnemyAll,
            rangeType = RangeType.Fan,
            rangeValue = r,
            rangeAgle = angle,
        };
        SetSelectionPosition(_owner.transform.position + _owner.transform.forward * r);
    }


    private void OnDrawGizmos()
    {
        // 只在编辑器和运行时显示
        if (fanRoot == null || !fanRoot.activeInHierarchy || _curSkillPack == null)
            return;
        if (_curSkillPack.rangeType != RangeType.Fan)
            return;

        // 设置射线颜色
        Gizmos.color = Color.cyan;

        float halfAngle = _curSkillPack.rangeAgle / 2f;
        int rayCount = Mathf.CeilToInt(_curSkillPack.rangeAgle / 5f);
        Vector3 origin = fanRoot.transform.position;
        Vector3 forward = fanRoot.transform.forward;

        for (int i = 0; i <= rayCount; i++)
        {
            float angle = -halfAngle + i * (_curSkillPack.rangeAgle / rayCount);
            Vector3 dir = Quaternion.Euler(0, angle, 0) * forward;
            Vector3 end = origin + dir.normalized * _curSkillPack.rangeValue;

            // 射线可视化
            Gizmos.DrawRay(origin, dir.normalized * _curSkillPack.rangeValue);

            // 可选：命中目标时画球
#if UNITY_EDITOR
            if (Physics.Raycast(origin, dir, out RaycastHit hit, _curSkillPack.rangeValue))
            {
                Gizmos.color = Color.red;
                Gizmos.DrawSphere(hit.point, 0.15f);
                Gizmos.color = Color.cyan;
            }
#endif
        }
    }
}
