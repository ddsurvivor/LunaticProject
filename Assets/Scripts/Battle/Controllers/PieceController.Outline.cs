using UnityEngine;

public partial class PieceController
{
    private bool outlineHovered, outlineTargeted;
    private bool outlineSelected; // 出手会关闭范围圈，选中状态持续到取消选择。
    private bool outlinePinned; // 敌方目标线的锁定独立于行动者选择和范围预览。
    private MeshRenderer outlineRenderer;
    protected MeshRenderer factionDisc; // 装置按实际显示的底圈拾取鼠标。
    private MaterialPropertyBlock outlineProperties;

    /// <summary>更新鼠标悬停提示，移开后仍保留技能目标和行动提示。</summary>
    public virtual void ShowOutline(bool option) => outlineHovered = option;

    /// <summary>同步敌方目标线的锁定提示，不改变行动者或攻击目标。</summary>
    internal void SetPinnedOutline(bool pinned) => outlinePinned = pinned;

    private void ResetOutline()
    {
        outlineHovered = outlineTargeted = outlineSelected = outlinePinned = false;
        if (outlineRenderer != null) outlineRenderer.enabled = false;
        if (factionDisc != null) factionDisc.gameObject.SetActive(false);
        if (outlineEffect != null) outlineEffect.SetActive(false);
    }

    /// <summary>刷新棋子描边和阵营底圈，独立装置可以指定可见基座的落点和世界半径。</summary>
    protected void RefreshOutline(Transform discAnchor = null, float discRadius = .55f)
    {
        bool acting = outlineSelected || IsPerformingAction || (rangeUI != null && rangeUI.selectCircle != null &&
            rangeUI.selectCircle.activeInHierarchy);
        bool frozen = pieceDisplay != null && pieceDisplay.BurstFrozen;
        var source = pieceDisplay != null ? pieceDisplay.pieceSpriteRenderer : null;
        // 底圈跟随真实棋子，预览或隐藏的棋子不单独露出位置。
        bool visible = !(this is RangeBarrier) && source != null && source.enabled && !source.forceRenderingOff && source.gameObject.activeInHierarchy &&
            source.sprite != null && source.color.a > 0 && unitAttrCenter != null && !isDead;
        Color faction = isPlayerPiece ? BattleRangeStyle.Ally : BattleRangeStyle.Attack;
        if (visible)
        {
            if (factionDisc == null && this is EnemyController)
            {
                // 旧敌人使用三种命名的脚下标记，避免和新底圈叠加。
                var marker = transform.Find("mark") ?? transform.Find("posUI") ?? transform.Find("CardGameUI_13");
                if (marker != null && marker.TryGetComponent<SpriteRenderer>(out var legacy)) legacy.enabled = false;
            }
            Color discColor = acting && isPlayerPiece ? BattleRangeStyle.Move : faction;
            discColor.a = source.color.a;
            var foot = discAnchor != null ? discAnchor : transform;
            BattleRangeStyle.ShowDisc(ref factionDisc, foot, foot.position + Vector3.up * .08f, discRadius, discColor);
        }
        else if (factionDisc != null) factionDisc.gameObject.SetActive(false);
        if (!(outlineHovered || outlineTargeted || outlinePinned || acting || frozen) || source == null ||
            (this is EnemyController enemy && !enemy.isActived && !frozen) ||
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
        outlineRenderer.sortingLayerID = source.sortingLayerID;
        outlineRenderer.sortingOrder = source.sortingOrder;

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
