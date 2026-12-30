using UnityEngine;

/// <summary>保留旧预制体引用；遮挡提示统一由 PieceController 的当前帧描边绘制。</summary>
public class ObstructionOutline : MonoBehaviour
{
    [HideInInspector] public PieceDisplay piece;
    [HideInInspector] public SpriteMask sprite;
    [Tooltip("仅用于遮挡提示，不改变战斗视线或点击规则。")]
    public LayerMask obstacleLayer;
    [HideInInspector] public float checkRadius = 0.2f;
    [HideInInspector] public int rayCount = 5;
    [HideInInspector] public bool debugMode;
    [HideInInspector] public GameObject hightLight;

    private static readonly RaycastHit[] Hits = new RaycastHit[32]; // 共用无分配缓冲，查询在主线程顺序执行。

    private void OnEnable() => CheckUpdate();
    private void OnDisable() => CheckUpdate();

    /// <summary>关闭旧 SpriteMask 提示，避免与 B110 当前帧描边重复显示。</summary>
    public void CheckUpdate()
    {
        if (hightLight != null) hightLight.SetActive(false);
    }

    /// <summary>按实际相机到当前精灵九个采样点的射线检测部分遮挡；忽略触发器和自身。</summary>
    internal static bool IsObstructed(SpriteRenderer source, Transform owner, Camera camera, int layers)
    {
        if (camera == null || layers == 0) return false;
        var bounds = source.sprite.bounds;
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        {
            // 采样精灵平面而非世界轴包围盒，随当前帧、旋转、缩放和翻转变化。
            var local = bounds.center + Vector3.Scale(bounds.extents, new Vector3(x * .8f, y * .8f, 0));
            if (source.flipX) local.x = -local.x;
            if (source.flipY) local.y = -local.y;
            var target = source.transform.TransformPoint(local);
            var viewport = camera.WorldToViewportPoint(target);
            if (viewport.z <= camera.nearClipPlane || viewport.z >= camera.farClipPlane ||
                viewport.x < 0 || viewport.x > 1 || viewport.y < 0 || viewport.y > 1) continue;
            var ray = camera.ViewportPointToRay(viewport);
            float distance = Vector3.Dot(target - ray.origin, ray.direction) - .02f;
            if (distance <= 0) continue;
            int count = Physics.RaycastNonAlloc(ray, Hits, distance, layers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!Hits[i].transform.IsChildOf(owner)) return true;
        }
        return false;
    }
}
