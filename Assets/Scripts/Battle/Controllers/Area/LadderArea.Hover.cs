using UnityEngine;
using UnityEngine.EventSystems;
using System.Collections.Generic;

public partial class LadderArea
{
    [Header("楼梯悬停描边")]
    [SerializeField] private SpriteRenderer[] hoverSprites = new SpriteRenderer[0];
    [SerializeField, Tooltip("我方行动时常显本层攀爬区域，无需悬停楼梯美术。")]
    private bool showFloorZone;
    private MeshRenderer[] hoverOutlines;
    private MaterialPropertyBlock hoverProperties;
    private bool pointerInside;
    private readonly Dictionary<Sprite, (Vector2[] vertices, ushort[] triangles)> hoverMeshes = new();

    private void OnMouseEnter() { pointerInside = true; RefreshHover(); }
    private void OnMouseExit() { pointerInside = false; RefreshHover(); }
    private void OnDisable() { pointerInside = false; HideHover(); }
    private void LateUpdate() => RefreshHover();

    private void HideHover()
    {
        if (highlightEffect != null) highlightEffect.SetActive(false);
        HideOutlines();
    }

    private void HideOutlines()
    {
        if (hoverOutlines == null) return;
        foreach (var outline in hoverOutlines) if (outline != null) outline.enabled = false;
    }

    private void RefreshHover()
    {
        var battle = BattleScene.Ins != null ? BattleScene.Ins.BM : null;
        var actor = battle != null ? battle.ActivePiece : null;
        bool hit = hoverSprites.Length > 0 ? HitsVisibleStairs() : pointerInside;
        bool visible = hit && ableToTrigger && battle != null && battle.CanInspectEnemyTargets &&
            !(EventSystem.current != null && EventSystem.current.IsPointerOverGameObject());
        // 箱体前的梯子可能被遮挡，常显入口只跟随行动者楼层，描边仍要求悬停。
        bool showZone = showFloorZone && HasPlayerZones && ableToTrigger && actor != null && battle.CanInspectEnemyTargets;
        if (!visible && !showZone) { HideHover(); return; }
        if (highlightEffect != null) highlightEffect.SetActive(true);
        if (HasPlayerZones)
        {
            // 提示取当前行动者所在楼层，鼠标位置不改变实际攀爬资格。
            downZone.enabled = actor != null && Mathf.Abs(actor.transform.position.y - downPos.position.y) < 1f;
            upZone.enabled = actor != null && Mathf.Abs(actor.transform.position.y - upPos.position.y) < 1f;
        }
        if (!visible) { HideOutlines(); return; }
        if (hoverOutlines == null)
        {
            hoverOutlines = new MeshRenderer[hoverSprites.Length];
            hoverProperties = new MaterialPropertyBlock();
        }
        for (int i = 0; i < hoverSprites.Length; i++)
        {
            if (hoverOutlines[i] != null) hoverOutlines[i].enabled = false;
            var source = hoverSprites[i];
            if (source == null || source.sprite == null || !source.enabled || !source.gameObject.activeInHierarchy) continue;
            var sprite = source.sprite;
            if (sprite.packed && (sprite.packingMode == SpritePackingMode.Tight || sprite.packingRotation != SpritePackingRotation.None)) continue;
            if (hoverOutlines[i] == null)
                hoverOutlines[i] = Instantiate(Resources.Load<MeshRenderer>("Battle/PieceOutline"), source.transform, false);
            var outline = hoverOutlines[i];
            var rect = sprite.textureRect;
            var size = rect.size / sprite.pixelsPerUnit;
            var center = (sprite.textureRectOffset + rect.size * .5f - sprite.pivot) / sprite.pixelsPerUnit;
            float sx = source.flipX ? -1f : 1f, sy = source.flipY ? -1f : 1f;
            outline.transform.localPosition = new Vector3(center.x * sx, center.y * sy, -.001f);
            outline.transform.localScale = new Vector3(size.x * sx, size.y * sy, 1);
            outline.sortingLayerID = source.sortingLayerID;
            outline.sortingOrder = source.sortingOrder + 1;
            var texture = sprite.texture;
            hoverProperties.SetTexture("_MainTex", texture);
            hoverProperties.SetVector("_UVRect", new Vector4(rect.xMin / texture.width, rect.yMin / texture.height, rect.xMax / texture.width, rect.yMax / texture.height));
            hoverProperties.SetColor("_OutlineColor", new Color(1f, .75f, .15f, source.color.a));
            hoverProperties.SetFloat("_OutlineWidth", 2f);
            hoverProperties.SetFloat("_GlowWidth", 4f);
            outline.SetPropertyBlock(hoverProperties);
            outline.enabled = true;
        }
    }

    private bool HitsVisibleStairs()
    {
        var camera = Camera.main;
        if (camera == null) return false;
        var ray = camera.ScreenPointToRay(Input.mousePosition);
        // 美术和旧交互代理并不重合，悬停只读取实际楼梯精灵，不扩大攀爬区域。
        foreach (var source in hoverSprites)
        {
            if (source == null || !source.enabled || !source.gameObject.activeInHierarchy || source.sprite == null || source.color.a <= 0) continue;
            var t = source.transform;
            if (!new Plane(t.forward, t.position).Raycast(ray, out var distance)) continue;
            var point = (Vector2)t.InverseTransformPoint(ray.GetPoint(distance));
            if (source.flipX) point.x = -point.x;
            if (source.flipY) point.y = -point.y;
            var sprite = source.sprite;
            if (!sprite.bounds.Contains(point)) continue;
            if (!hoverMeshes.TryGetValue(sprite, out var mesh))
                hoverMeshes[sprite] = mesh = (sprite.vertices, sprite.triangles);
            for (int i = 0; i < mesh.triangles.Length; i += 3)
            {
                var a = mesh.vertices[mesh.triangles[i]];
                var b = mesh.vertices[mesh.triangles[i + 1]];
                var c = mesh.vertices[mesh.triangles[i + 2]];
                if (Mathf.Abs(Cross(b - a, c - a)) < 1e-8f) continue;
                float ab = Cross(b - a, point - a), bc = Cross(c - b, point - b), ca = Cross(a - c, point - c);
                if (ab >= 0 && bc >= 0 && ca >= 0 || ab <= 0 && bc <= 0 && ca <= 0) return true;
            }
        }
        return false;

        static float Cross(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;
    }

    private void OnDestroy()
    {
        if (hoverOutlines == null) return;
        foreach (var outline in hoverOutlines) if (outline != null) Destroy(outline.gameObject);
    }
}
