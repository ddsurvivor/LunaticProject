using System.Collections.Generic;
using UnityEngine;

/// <summary>范围与路径共用的颜色和深度材质；运行时实例由调用者释放。</summary>
public static class BattleRangeStyle
{
    public static readonly Color Move = new Color32(255, 182, 50, 255);
    public static readonly Color Ally = new Color32(84, 213, 255, 255);
    public static readonly Color Attack = new Color32(255, 99, 77, 255);
    public static readonly Color Support = new Color32(86, 223, 175, 255);
    public static readonly Color Unavailable = new Color32(166, 176, 186, 166);
    private static readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();

    /// <summary>将预览放到楼面与棋子之间。复用到普通地面时恢复该指示器原来的排序。</summary>
    internal static void SortOnFloor(Renderer preview, int pieceOrder, int groundOrder = 20, int? groundLayer = null)
    {
        int layer = pieceOrder > 0 ? SortingLayer.NameToID("Piece") : groundLayer ?? SortingLayer.NameToID("BGUI");
        int order = pieceOrder > 0 ? pieceOrder - 1 : groundOrder;
        if (preview.sortingLayerID != layer) preview.sortingLayerID = layer;
        if (preview.sortingOrder != order) preview.sortingOrder = order;
    }

    /// <summary>实例化已配置的战场线，路径和范围使用世界单位平铺虚线。</summary>
    public static LineRenderer CreateLine(Transform parent, string name, bool dashed = false)
    {
        var line = Object.Instantiate(Resources.Load<LineRenderer>("Battle/IndicatorLine"), parent, false);
        line.name = name;
        if (dashed) SetDashed(line);
        return line;
    }

    /// <summary>切换复用线段的虚线、柔边和实心准星样式。</summary>
    public static void SetDashed(LineRenderer line, bool soft = false, bool solid = false)
    {
        line.textureMode = LineTextureMode.Tile;
        properties.Clear();
        properties.SetFloat("_Dash", solid ? 0 : 2f);
        properties.SetFloat("_Soft", soft ? 1 : 0);
        line.SetPropertyBlock(properties);
    }

    /// <summary>复用场景中的敌人目标线，保留每条线各自的呼吸动画。</summary>
    public static void SetThreat(LineRenderer line)
    {
        line.sharedMaterial = Resources.Load<Material>("Battle/Indicator");
        line.textureMode = LineTextureMode.Stretch;
        line.startColor = line.endColor = Attack;
        line.widthMultiplier = 0.09f;
        properties.Clear();
        properties.SetFloat("_Flow", 1);
        line.SetPropertyBlock(properties);
    }

    /// <summary>圆盘只负责填色，位置和半径取自战斗规则。</summary>
    public static void ShowDisc(ref MeshRenderer disc, Transform parent, Vector3 center, float radius, Color color, bool fillOnly = false)
    {
        if (disc == null)
            disc = Object.Instantiate(Resources.Load<MeshRenderer>("Battle/IndicatorDisc"), parent, false);
        disc.transform.SetPositionAndRotation(center, Quaternion.Euler(90, 0, 0));
        var scale = parent.lossyScale;
        disc.transform.localScale = new Vector3(2 * radius / Mathf.Max(.001f, Mathf.Abs(scale.x)),
            2 * radius / Mathf.Max(.001f, Mathf.Abs(scale.z)), 1);
        // 保留调用方绑定的楼层裁剪参数。
        disc.GetPropertyBlock(properties);
        properties.SetColor("_DiscColor", color);
        properties.SetFloat("_FillOnly", fillOnly ? 1 : 0);
        disc.SetPropertyBlock(properties);
        disc.gameObject.SetActive(true);
    }

    /// <summary>创建范围与路径共用样式的独占材质，由调用者在销毁时释放。</summary>
    public static Material CreateMaterial()
    {
        return new Material(Resources.Load<Shader>("Battle/RangeOutline")) { name = "BattleRangeRuntime" };
    }

    /// <summary>为世界坐标范围线、路径和标记设置相同宽度及深度材质。</summary>
    public static void Configure(LineRenderer line, Material material, Color color)
    {
        line.sharedMaterial = material;
        line.useWorldSpace = true;
        line.widthMultiplier = 0.045f;
        line.startColor = line.endColor = color;
        // 地板也是透明精灵，默认排序层的运行时绘线会被其覆盖；沿用原范围节点的战场 UI 排序。
        line.sortingLayerName = "BGUI";
        line.sortingOrder = 20;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.numCornerVertices = 3;
        line.numCapVertices = 3;
    }
}

public partial class RangeUI
{
    private Material rangeMaterial; // 此范围实例独占，销毁时释放。
    private readonly List<LineRenderer> outlines = new List<LineRenderer>();
    private int outlineCount;
    private int previewFloor; // 同一次绘制的范围线、准星和填充共用楼面查询。
    private MeshRenderer areaDisc;
    private LineRenderer destinationMarker;
    private readonly List<Vector3> outlinePoints = new List<Vector3>(100);
    private const float SurfaceOffset = 0.08f; // 米；与路径、准星使用相同离地高度。

    private void PreparePresentation()
    {
        if (rangeMaterial != null) return;
        rangeMaterial = BattleRangeStyle.CreateMaterial();
        // 运行时复制模板时不继承模板的绘线实例。
        foreach (var line in GetComponentsInChildren<LineRenderer>(true))
            if (line.name.StartsWith("RangeOutline") || line.name == "MoveDestination") { line.gameObject.SetActive(false); Destroy(line.gameObject); }
        foreach (var mesh in GetComponentsInChildren<MeshRenderer>(true))
            if (mesh.name == "IndicatorDisc(Clone)") { mesh.gameObject.SetActive(false); Destroy(mesh.gameObject); }
        // 保留旧节点供警戒方向与落点接口使用，关闭旧填充，避免图片尺寸改变实际几何。
        foreach (var root in new[] { circle, attackCircle, skillCircle, grenadeCircle, fanRoot, arcRoot, moveIcon, attackIcon, skillIcon })
        {
            if (root == null) continue;
            foreach (var graphic in root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
            { graphic.enabled = false; graphic.raycastTarget = false; }
            foreach (var sprite in root.GetComponentsInChildren<SpriteRenderer>(true)) sprite.enabled = false;
        }
        foreach (var root in new[] { moveIcon, attackIcon, skillIcon, highlightCircle, selectCircle })
        {
            if (root == null) continue;
            foreach (var graphic in root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true))
            { graphic.raycastTarget = false; graphic.material = rangeMaterial; }
            foreach (var sprite in root.GetComponentsInChildren<SpriteRenderer>(true)) sprite.sharedMaterial = rangeMaterial;
        }
        Tint(moveIcon, BattleRangeStyle.Move);
        Tint(selectCircle, BattleRangeStyle.Move);
    }

    private static void Tint(GameObject root, Color color)
    {
        if (root == null) return;
        foreach (var sprite in root.GetComponentsInChildren<SpriteRenderer>(true)) sprite.color = color;
        foreach (var graphic in root.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) graphic.color = color;
    }

    private void RefreshTargets()
    {
        if (_curSkillPack == null) return;
        if (_owner == null || _owner.isDead || !_owner.gameObject.activeInHierarchy)
        { CloseRange(); return; }
        if (_curSkillPack.IsOrbitalStrike)
        {
            bool allowed = !missingOrbitalGround &&
                BattleRangeRules.CanReach(_owner, _curSkillPack, _owner.transform.position, _selectionPosition);
            skillIcon.SetActive(allowed);
            grenadeCircle.SetActive(allowed);
            if (!allowed)
            {
                if (_curTargets.Count > 0) ApplyTargets(new List<PieceController>());
                return;
            }
        }
        // 包括点击确认在内，每次都重验目标存活、阵营及可达性。失效时不转打旁边的棋子。
        bool locked = aimedAnchor != null && aimedAnchor.TryAim(_owner, _curSkillPack, out _selectionPosition);
        _selectionPosition = BattleRangeRules.ClampPosition(_owner, _curSkillPack, _selectionPosition);
        _curRange = BattleRangeRules.CastRange(_owner, _curSkillPack, _selectionPosition);
        if (aimedAnchor == null) ApplyTargets(SkillTargeting.Query(_owner, _curSkillPack, _selectionPosition));
        else ApplyTargets(locked ? new List<PieceController> { aimedAnchor } : new List<PieceController>());
    }

    private void LateUpdate()
    {
        if (_curSkillPack == null) return;
        RefreshTargets();
        DrawRangePresentation();
    }

    private void DrawRangePresentation()
    {
        PreparePresentation();
        if (_curSkillPack?.IsOrbitalStrike == true && !skillIcon.activeSelf)
        {
            HideRangePresentation();
            return;
        }
        outlineCount = 0;
        Vector3 origin = _owner != null ? _owner.transform.position : transform.position - Vector3.up * 0.1f;
        previewFloor = BattleFloorSorting.OrderAt(transform, origin);
        if (_curSkillPack == null)
        {
            if (circle.activeSelf || attackCircle.activeSelf)
                Ring(origin, _curRange, circle.activeSelf ? BattleRangeStyle.Move : BattleRangeStyle.Attack);
        }
        else
        {
            var skill = _curSkillPack;
            // 跨层瞄准时也要看见落在上层的准星。
            previewFloor = Mathf.Max(previewFloor, BattleFloorSorting.OrderAt(transform, _selectionPosition));
            Color color = isPlayerRange ? Color.white : BattleRangeStyle.Attack;
            bool valid = _curTargets.Count > 0 || skill.target == SkillTarget.Area || skill.IsOrbitalStrike;
            Color aimColor = valid ? color : BattleRangeStyle.Unavailable;
            Tint(skillIcon, aimColor);
            Tint(attackIcon, aimColor);
            foreach (var target in _curTargets)
            {
                if (target == null) continue;
                if (target.hightlightEffect != null) target.hightlightEffect.SetActive(false);
                if (target.rangeUI != null) target.rangeUI.highlightCircle.SetActive(false);
            }
            Vector3 forward = _selectionPosition - origin;
            forward.y = 0;
            if (forward.sqrMagnitude < 0.0001f) forward = _owner.transform.forward;
            forward.Normalize();
            Color boundary = color; boundary.a = 0.4f;
            if (skill.target == SkillTarget.Self) Ring(origin, SkillTargeting.SingleTargetRadius, aimColor);
            else switch (skill.rangeType)
            {
                case RangeType.Circle:
                    Ring(origin, _curRange, boundary);
                    Ring(_selectionPosition, SkillTargeting.SingleTargetRadius, aimColor);
                    break;
                case RangeType.Grenade:
                    Ring(origin, _curRange, boundary);
                    BattleRangeStyle.ShowDisc(ref areaDisc, transform, _selectionPosition + Vector3.up * SurfaceOffset,
                        skill.explodeRadius, aimColor, true);
                    Ring(_selectionPosition, skill.explodeRadius, aimColor);
                    break;
                case RangeType.Nova:
                    float novaRadius = skill.explodeRadius > 0 ? skill.explodeRadius : skill.rangeValue;
                    BattleRangeStyle.ShowDisc(ref areaDisc, transform, origin + Vector3.up * SurfaceOffset,
                        novaRadius, aimColor, true);
                    Ring(origin, novaRadius, aimColor);
                    break;
                case RangeType.Fan:
                    Sector(origin, forward, Mathf.Min(1f, skill.rangeValue), skill.rangeValue, skill.rangeAgle / 2f, color);
                    break;
                case RangeType.Arc:
                    forward = SkillTargeting.GetArcForward(_selectionPosition - origin, forward, skill);
                    float radius = SkillTargeting.GetArcRadius(skill);
                    Sector(SkillTargeting.GetArcCenter(origin, forward, skill), Vector3.Cross(Vector3.up, forward),
                        Mathf.Max(0, radius - skill.arcWeight / 2f), Mathf.Max(0, radius + skill.arcWeight / 2f),
                        SkillTargeting.GetArcHalfAngle(skill), color);
                    break;
            }
            if (skill.target != SkillTarget.Self && skill.rangeType != RangeType.Nova)
            {
                outlinePoints.Clear();
                for (int i = 0; i <= 4; i++)
                    outlinePoints.Add(_selectionPosition + Vector3.up * SurfaceOffset +
                        Quaternion.AngleAxis(i * 90, Vector3.up) * Vector3.forward * .18f);
                DrawOutline(aimColor, .09f, true);
                if (skill.rangeType == RangeType.Grenade && !skill.IsOrbitalStrike)
                {
                    outlinePoints.Clear();
                    for (int i = 0; i <= 24; i++)
                    {
                        float t = i / 24f;
                        outlinePoints.Add(Vector3.Lerp(origin, _selectionPosition, t) +
                            Vector3.up * (SurfaceOffset + 8 * t * (1 - t)));
                    }
                    DrawOutline(aimColor, .09f);
                }
            }
            foreach (var target in _curTargets)
            {
                if (target == null) continue;
                Ring(target.TargetBase, target.TargetRadius,
                    target.isPlayerPiece ? BattleRangeStyle.Ally : BattleRangeStyle.Attack);
            }
            if (areaDisc != null && areaDisc.gameObject.activeSelf)
                BattleRangeStyle.SortOnFloor(areaDisc, previewFloor, 19);
            if (skill.IsOrbitalStrike) SetRangeMaterial(BattleScene.Ins.BM.OrbitalSupport.RangeMaterial);
        }
        for (int i = outlineCount; i < outlines.Count; i++) outlines[i].gameObject.SetActive(false);
    }

    private void SetRangeMaterial(Material material)
    {
        // 线和圆盘会被下一次移动或投掷复用，关闭轨道瞄准时恢复原材质。
        if (areaDisc != null) areaDisc.sharedMaterial = material;
        foreach (var line in outlines) line.sharedMaterial = material;
    }

    private void Ring(Vector3 center, float radius, Color color)
    {
        Arc(center, Vector3.forward, Mathf.Max(0, radius), 180, color);
    }

    private void Sector(Vector3 center, Vector3 forward, float inner, float outer, float halfAngle, Color color)
    {
        Arc(center, forward, outer, halfAngle, color);
        if (inner > 0) Arc(center, forward, inner, halfAngle, color);
        foreach (float angle in new[] { -halfAngle, halfAngle })
        {
            Vector3 dir = Quaternion.AngleAxis(angle, Vector3.up) * forward;
            outlinePoints.Clear();
            outlinePoints.Add(center + dir * inner + Vector3.up * SurfaceOffset);
            outlinePoints.Add(center + dir * outer + Vector3.up * SurfaceOffset);
            DrawOutline(color);
        }
    }

    private void Arc(Vector3 center, Vector3 forward, float radius, float halfAngle, Color color)
    {
        int steps = Mathf.Max(2, Mathf.CeilToInt(halfAngle * 2 / 4f));
        outlinePoints.Clear();
        for (int i = 0; i <= steps; i++)
            outlinePoints.Add(center + Quaternion.AngleAxis(Mathf.Lerp(-halfAngle, halfAngle, i / (float)steps),
                Vector3.up) * forward * radius + Vector3.up * SurfaceOffset);
        DrawOutline(color);
    }

    private void DrawOutline(Color color, float? width = null, bool solid = false)
    {
        if (outlineCount == outlines.Count)
        {
            var line = BattleRangeStyle.CreateLine(transform, "RangeOutline" + outlineCount);
            outlines.Add(line);
        }
        var outline = outlines[outlineCount++];
        BattleRangeStyle.SortOnFloor(outline, previewFloor);
        outline.gameObject.SetActive(true);
        // 范围线会在技能瞄准与普通范围间复用，每次绘制按当前用途恢复宽度。
        outline.widthMultiplier = width ?? Mathf.Max(0.01f,
            circle.activeSelf ? moveRangeLineWidth : skillRangeLineWidth);
        BattleRangeStyle.SetDashed(outline, !width.HasValue, solid);
        outline.startColor = outline.endColor = color;
        outline.positionCount = outlinePoints.Count;
        for (int i = 0; i < outlinePoints.Count; i++) outline.SetPosition(i, outlinePoints[i]);
    }

    private void DrawDestinationMarker(Vector3 position)
    {
        PreparePresentation();
        if (destinationMarker == null)
        {
            destinationMarker = BattleRangeStyle.CreateLine(transform, "MoveDestination");
        }
        BattleRangeStyle.SortOnFloor(destinationMarker, BattleFloorSorting.OrderAt(transform, position));
        destinationMarker.gameObject.SetActive(_isShowMoveIcon);
        destinationMarker.startColor = destinationMarker.endColor =
            moveDestinationHasCover ? BattleRangeStyle.Support : BattleRangeStyle.Move;
        if (moveDestinationHasCover)
        {
            // 掩体落点改画盾形轮廓，避免与普通菱形落点混淆。
            destinationMarker.positionCount = 6;
            var center = position + Vector3.up * SurfaceOffset;
            destinationMarker.SetPosition(0, center + new Vector3(-0.3f, 0, 0.25f));
            destinationMarker.SetPosition(1, center + new Vector3(0.3f, 0, 0.25f));
            destinationMarker.SetPosition(2, center + new Vector3(0.25f, 0, -0.16f));
            destinationMarker.SetPosition(3, center + new Vector3(0, 0, -0.4f));
            destinationMarker.SetPosition(4, center + new Vector3(-0.25f, 0, -0.16f));
            destinationMarker.SetPosition(5, center + new Vector3(-0.3f, 0, 0.25f));
        }
        else
        {
            destinationMarker.positionCount = 5;
            for (int i = 0; i < 5; i++)
                destinationMarker.SetPosition(i, position + Vector3.up * SurfaceOffset +
                    Quaternion.AngleAxis(i * 90, Vector3.up) * Vector3.forward * 0.35f);
        }
    }

    private void HideRangePresentation()
    {
        if (areaDisc != null) areaDisc.gameObject.SetActive(false);
        foreach (var line in outlines) if (line != null) line.gameObject.SetActive(false);
        if (destinationMarker != null) destinationMarker.gameObject.SetActive(false);
    }

    private void OnDestroy()
    {
        ApplyTargets(new List<PieceController>());
        if (rangeMaterial != null) Destroy(rangeMaterial);
    }
}
