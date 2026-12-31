using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine;

/// <summary>挂在可行走顶面的碰撞体上，仅提升脚点落在该面的棋子，不改变物理层。</summary>
[DisallowMultipleComponent]
[AddComponentMenu("战斗搭建/高台棋子排序")]
public sealed class BattleFloorSorting : MonoBehaviour
{
    [SerializeField, LabelText("棋子在 Piece 层的顺序"), Range(2, 32767)]
    [Tooltip("高于地面至少 2 级，为阴影和底圈留出 1 级。")]
    private int pieceOrder = 103;
    [SerializeField, LabelText("脚底高度容差"), Min(0.01f)]
    private float heightTolerance = .45f;

    private static readonly List<BattleFloorSorting> active = new();
    private Collider surface;

    private void OnEnable()
    {
        if (!TryGetComponent(out surface))
        {
            Debug.LogWarning("高台棋子排序需要和地面碰撞体挂在同一物体上。", this);
            return;
        }
        active.Add(this);
    }

    private void OnDisable() => active.Remove(this);

    /// <summary>沿脚底向下查实际楼面，重叠处取最高排序。返回 0 表示使用预制体原值。</summary>
    internal static int OrderAt(Transform foot)
    {
        if (active.Count == 0) return 0;
        var point = foot.position;
        int order = 0;
        foreach (var floor in active)
        {
            if (floor == null || floor.pieceOrder <= order || floor.surface == null ||
                !floor.surface.enabled || floor.gameObject.scene != foot.gameObject.scene) continue;
            // 只检测这块楼板的轮廓，避免桥下、凹角和旁边同高度的棋子误换层。
            float margin = floor.heightTolerance;
            var ray = new Ray(point + Vector3.up * margin, Vector3.down);
            if (floor.surface.Raycast(ray, out var hit, margin * 2f) && hit.normal.y > .5f)
                order = floor.pieceOrder;
        }
        return order;
    }
}
