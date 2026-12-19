using UnityEngine;
using UnityEngine.Rendering;

public partial class PieceController
{
    private bool outlineHovered, outlineTargeted;
    private bool outlineSelected; // 出手会关闭范围圈，选中状态持续到取消选择。
    private bool outlinePinned; // 敌方目标线的锁定独立于行动者选择和范围预览。
    private MeshRenderer outlineRenderer;
    private MaterialPropertyBlock outlineProperties;

    /// <summary>更新鼠标悬停提示，移开后仍保留技能目标和行动提示。</summary>
    public virtual void ShowOutline(bool option) => outlineHovered = option;

    /// <summary>同步敌方目标线的锁定提示，不改变行动者或攻击目标。</summary>
    internal void SetPinnedOutline(bool pinned) => outlinePinned = pinned;

    private void ResetOutline()
    {
        outlineHovered = outlineTargeted = outlineSelected = outlinePinned = false;
        if (outlineRenderer != null) outlineRenderer.enabled = false;
        if (outlineEffect != null) outlineEffect.SetActive(false);
    }

    private void RefreshOutline()
    {
        bool acting = outlineSelected || IsPerformingAction || (rangeUI != null && rangeUI.selectCircle != null &&
            rangeUI.selectCircle.activeInHierarchy);
        bool frozen = pieceDisplay != null && pieceDisplay.BurstFrozen;
        var source = pieceDisplay != null ? pieceDisplay.pieceSpriteRenderer : null;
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
            var layer = new GameObject("PieceOutline");
            layer.transform.SetParent(source.transform, false);
            layer.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            outlineRenderer = layer.AddComponent<MeshRenderer>();
            outlineRenderer.sharedMaterial = Resources.Load<Material>("Battle/PieceOutline");
            outlineRenderer.shadowCastingMode = ShadowCastingMode.Off;
            outlineRenderer.receiveShadows = false;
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
        Color color = isPlayerPiece ? new Color32(84, 213, 255, 255) : new Color32(255, 99, 77, 255);
        if (acting && !outlineTargeted && !frozen) color = new Color32(255, 182, 50, 255);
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
