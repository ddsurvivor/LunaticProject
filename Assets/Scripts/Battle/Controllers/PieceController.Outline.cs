using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public partial class PieceController
{
    private bool outlineHovered, outlineTargeted;
    private bool outlineSelected; // 出手会关闭范围圈，选中状态持续到取消选择。
    private bool outlinePinned; // 敌方目标线的锁定独立于行动者选择和范围预览。
    private MeshRenderer outlineRenderer;
    private MeshRenderer factionDisc; // 单体选取使用实际绘制的底圈。
    private MaterialPropertyBlock outlineProperties;
    private Material outlineDefaultMaterial;
    private static Material obstructionMaterial;
    private ObstructionOutline legacyObstruction;
    private bool obstructionInitialized;
    private bool outlineRevealed; // 本次生命已显现的敌人死亡冻结时，不能因清除激活标记提前丢失描边。
    private static int defaultObstacleLayers = -1; // 在主线程首次刷新时解析项目层，避免加载线程调用 Unity API。
    private int floorOrder;
    private List<(Renderer part, int layer, int order)> floorParts;
    private SortingGroup floorGroup;
    private int originalGroupOrder;

    private void RefreshFloorOrder(SpriteRenderer body)
    {
        int order = body != null ? BattleFloorSorting.OrderAt(transform) : 0;
        if (floorOrder == order) return;
        RestoreFloorOrder();
        if (order == 0) return;

        // 仅进出平台时记录和修改棋子部件。独立范围特效、UI 和受遮挡描边保留自身排序。
        int layer = SortingLayer.NameToID("Piece");
        floorOrder = order;
        floorParts ??= new();
        var group = body.GetComponentInParent<SortingGroup>();
        if (group != null && group.enabled && group.transform.IsChildOf(transform) && group.sortingLayerID == layer)
        {
            floorGroup = group;
            originalGroupOrder = group.sortingOrder;
            group.sortingOrder = order;
        }
        int baseOrder = body.sortingOrder;
        foreach (var part in GetComponentsInChildren<SpriteRenderer>(true))
        {
            if (part.sortingLayerID != layer || part.sortingOrder > baseOrder ||
                floorGroup != null && part.transform.IsChildOf(floorGroup.transform)) continue;
            floorParts.Add((part, layer, part.sortingOrder));
            part.sortingOrder = part.sortingOrder < baseOrder ? order - 1 : order;
        }
        if (factionDisc != null && (floorGroup == null || !factionDisc.transform.IsChildOf(floorGroup.transform)))
        {
            floorParts.Add((factionDisc, factionDisc.sortingLayerID, factionDisc.sortingOrder));
            factionDisc.sortingLayerID = layer;
            factionDisc.sortingOrder = order - 1;
        }
    }

    private void RestoreFloorOrder()
    {
        if (floorOrder == 0) return;
        if (floorGroup != null) floorGroup.sortingOrder = originalGroupOrder;
        floorGroup = null;
        foreach (var (part, layer, order) in floorParts)
        {
            if (part == null) continue;
            part.sortingLayerID = layer;
            part.sortingOrder = order;
        }
        floorParts.Clear();
        floorOrder = 0;
    }

    /// <summary>更新鼠标悬停提示，移开后仍保留技能目标和行动提示。</summary>
    public virtual void ShowOutline(bool option) => outlineHovered = option;

    /// <summary>同步敌方目标线的锁定提示，不改变行动者或攻击目标。</summary>
    internal void SetPinnedOutline(bool pinned) => outlinePinned = pinned;

    private void ResetOutline()
    {
        RestoreFloorOrder();
        outlineHovered = outlineTargeted = outlineSelected = outlinePinned = false;
        outlineRevealed = false;
        if (outlineRenderer != null) outlineRenderer.enabled = false;
        if (factionDisc != null) factionDisc.gameObject.SetActive(false);
        if (outlineEffect != null) outlineEffect.SetActive(false);
    }

    /// <summary>刷新棋子描边和阵营底圈，装置和爆炸物使用独立基座与半径。</summary>
    protected void RefreshOutline()
    {
        bool acting = outlineSelected || IsPerformingAction || (rangeUI != null && rangeUI.selectCircle != null &&
            rangeUI.selectCircle.activeInHierarchy);
        bool frozen = pieceDisplay != null && pieceDisplay.BurstFrozen;
        var source = TargetSprite;
        if (!obstructionInitialized)
        {
            legacyObstruction = GetComponentInChildren<ObstructionOutline>(true);
            obstructionInitialized = true;
        }
        var outlineCamera = Camera.main;
        bool revealed = true;
        if (this is EnemyController enemy)
        {
            outlineRevealed |= enemy.isActived;
            revealed = enemy.isActived || (frozen && outlineRevealed);
        }
        // 底圈跟随真实棋子，预览或隐藏的棋子不单独露出位置。
        bool visible = revealed && !(this is RangeBarrier) && source != null && source.enabled && !source.forceRenderingOff && source.gameObject.activeInHierarchy &&
            source.sprite != null && source.color.a > 0 && unitAttrCenter != null && (!isDead || frozen);
        Color faction = isPlayerPiece ? BattleRangeStyle.Ally : BattleRangeStyle.Attack;
        if (visible && !isDead)
        {
            if (factionDisc == null && this is EnemyController)
            {
                // 旧敌人使用三种命名的脚下标记，避免和新底圈叠加。
                var marker = transform.Find("mark") ?? transform.Find("posUI") ?? transform.Find("CardGameUI_13");
                if (marker != null && marker.TryGetComponent<SpriteRenderer>(out var legacy)) legacy.enabled = false;
            }
            Color discColor = acting && isPlayerPiece ? BattleRangeStyle.Move : faction;
            discColor.a = source.color.a;
            var foot = targetAnchor != null ? targetAnchor : transform;
            BattleRangeStyle.ShowDisc(ref factionDisc, foot, foot.position + Vector3.up * .08f, TargetRadius, discColor);
        }
        else if (factionDisc != null) factionDisc.gameObject.SetActive(false);
        RefreshFloorOrder(source);
        if (defaultObstacleLayers < 0) defaultObstacleLayers = LayerMask.GetMask("Wall");
        int obstacleLayers = legacyObstruction != null ? legacyObstruction.obstacleLayer.value : defaultObstacleLayers;
        bool obstructed = visible && revealed && outlineCamera != null &&
            (outlineCamera.cullingMask & (1 << source.gameObject.layer)) != 0 &&
            ObstructionOutline.IsObstructed(source, transform, outlineCamera, obstacleLayers);
        if (!(outlineHovered || outlineTargeted || outlinePinned || acting || frozen || obstructed) || source == null ||
            !revealed ||
            !source.enabled || source.forceRenderingOff || !source.gameObject.activeInHierarchy ||
            source.sprite == null || source.color.a <= 0 || (unitAttrCenter != null && isDead && !frozen))
        {
            if (outlineRenderer != null) outlineRenderer.enabled = false;
            return;
        }

        var sprite = source.sprite;
        // 紧密拼接或旋转的图集不能用矩形 UV 取样，避免带出邻帧。
        if (sprite.packed && (sprite.packingMode == SpritePackingMode.Tight ||
            sprite.packingRotation != SpritePackingRotation.None))
        {
            if (outlineRenderer != null) outlineRenderer.enabled = false;
            return;
        }

        if (outlineRenderer == null)
        {
            outlineRenderer = Instantiate(Resources.Load<MeshRenderer>("Battle/PieceOutline"), source.transform, false);
            outlineDefaultMaterial = outlineRenderer.sharedMaterial;
            outlineProperties = new MaterialPropertyBlock();
        }

        // 以原始帧矩形和轴心重建独立平面，避开 Tight 网格对外圈的裁切。
        Rect rect = sprite.textureRect;
        Vector2 size = rect.size / sprite.pixelsPerUnit;
        Vector2 center = (sprite.textureRectOffset + rect.size * 0.5f - sprite.pivot) / sprite.pixelsPerUnit;
        float sx = source.flipX ? -1 : 1, sy = source.flipY ? -1 : 1;
        var t = outlineRenderer.transform;
        t.localPosition = new Vector3(center.x * sx, center.y * sy, 0);
        t.localScale = new Vector3(size.x * sx, size.y * sy, 1);
        t.gameObject.layer = source.gameObject.layer;
        // 仅遮挡提示越过场景实体，仍位于 UI/499 特效、迷雾和战斗界面下方。
        outlineRenderer.sortingLayerID = obstructed ? SortingLayer.NameToID("UI") : source.sortingLayerID;
        outlineRenderer.sortingOrder = obstructed ? 90 : source.sortingOrder;
        if (obstructed && obstructionMaterial == null)
            obstructionMaterial = Resources.Load<Material>("Battle/PieceOutlineXray");
        outlineRenderer.sharedMaterial = obstructed ? obstructionMaterial : outlineDefaultMaterial;

        var texture = sprite.texture;
        var uv = new Vector4(rect.xMin / texture.width, rect.yMin / texture.height,
            rect.xMax / texture.width, rect.yMax / texture.height);
        Color color = faction;
        if (acting && !outlineTargeted && !frozen) color = BattleRangeStyle.Move;
        color.a = source.color.a;
        float width = frozen ? 2.5f : outlineTargeted || outlinePinned || acting ? 2f : 1.5f;
        outlineProperties.SetTexture("_MainTex", texture);
        outlineProperties.SetVector("_UVRect", uv);
        outlineProperties.SetColor("_OutlineColor", color);
        outlineProperties.SetFloat("_OutlineWidth", width);
        outlineProperties.SetFloat("_GlowWidth", width * 2);
        outlineRenderer.SetPropertyBlock(outlineProperties);
        outlineRenderer.enabled = true;
    }
}
