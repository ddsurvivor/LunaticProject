using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine;

public partial class PieceController
{
    [SerializeField, ShowIf(nameof(ShowTargetFields))] private Transform targetAnchor; // 装置与爆炸物的可见基座，独立于爆心及碰撞。
    [SerializeField, ShowIf(nameof(ShowTargetFields)), Min(.01f)] private float targetRadius = 2.236f;
    [SerializeField, ShowIf(nameof(UsesStaticSprite))] private SpriteRenderer targetSprite; // 无 PieceDisplay 的桶身，不包含阴影和爆炸范围。
    private bool UsesStaticSprite => pieceDisplay == null && (targetAnchor != null || GetComponent<IEnemyExplosiveTarget>() != null);
    private bool ShowTargetFields => HasAimAnchor || UsesStaticSprite;
    internal bool HasAimAnchor => this is SceneBattleDevice || targetAnchor != null;
    internal Vector3 TargetBase => targetAnchor != null ? targetAnchor.position : transform.position;
    internal float TargetRadius => HasAimAnchor ? targetRadius : .55f;
    private SpriteRenderer TargetSprite => pieceDisplay != null ? pieceDisplay.pieceSpriteRenderer : targetSprite;
    private Dictionary<Sprite, (Vector2[] vertices, ushort[] indices)> pickMeshes;

    private bool CanPick
    {
        get
        {
            if (!isActiveAndEnabled || unitAttrCenter == null || isDead ||
                this is SceneBattleDevice device && !device.CanAimAtDevice) return false;
            var body = TargetSprite;
            return body != null && body.enabled && !body.forceRenderingOff && body.gameObject.activeInHierarchy &&
                body.sprite != null && body.color.a > 0;
        }
    }

    /// <summary>单体攻击先检查原实体，再检查可见基座中心，不将底圈半径计入射程。</summary>
    internal bool TryAim(PieceController caster, SkillPack skill, out Vector3 point)
    {
        point = transform.position;
        if (!CanPick || !SkillTargeting.IsValid(caster, this, skill)) return false;
        var origin = caster.transform.position;
        if (BattleRangeRules.CanReach(caster, skill, origin, this)) return true;
        point = TargetBase;
        return BattleRangeRules.CanReach(caster, skill, origin, point) &&
            BattleRangeRules.HasClearShot(caster, skill, origin, transform.position);
    }

    private bool HitsBody(Ray ray, out float distance)
    {
        distance = 0f;
        var body = TargetSprite;
        if (body == null || body.sprite == null) return false;
        var t = body.transform;
        var plane = new Plane(t.forward, t.position);
        if (!plane.Raycast(ray, out distance)) return false;
        var point = (Vector2)t.InverseTransformPoint(ray.GetPoint(distance));
        if (body.flipX) point.x = -point.x;
        if (body.flipY) point.y = -point.y;
        var sprite = body.sprite;
        if (!sprite.bounds.Contains(point)) return false;

        // 只测试当前本体帧的紧密网格，透明画布和范围粒子不抢选点，也不要求纹理开启读写。
        pickMeshes ??= new();
        if (!pickMeshes.TryGetValue(sprite, out var mesh))
            pickMeshes[sprite] = mesh = (sprite.vertices, sprite.triangles);
        for (int i = 0; i < mesh.indices.Length; i += 3)
        {
            var a = mesh.vertices[mesh.indices[i]];
            var b = mesh.vertices[mesh.indices[i + 1]];
            var c = mesh.vertices[mesh.indices[i + 2]];
            // 导入网格中有共线的三个顶点，不能让整条延长线都命中目标。
            if (Mathf.Abs(Cross(b - a, c - a)) < 1e-8f) continue;
            float ab = Cross(b - a, point - a), bc = Cross(c - b, point - b), ca = Cross(a - c, point - c);
            if (ab >= 0 && bc >= 0 && ca >= 0 || ab <= 0 && bc <= 0 && ca <= 0) return true;
        }
        return false;

        static float Cross(Vector2 u, Vector2 v) => u.x * v.y - u.y * v.x;
    }

    /// <summary>悬停和单体选敌共用可见轮廓及底圈拾取。身体重叠时，分别点脚下的底圈可以选中对应目标。</summary>
    internal static PieceController PickTarget(Ray ray, RaycastHit? ground, PieceController direct,
        PieceController caster = null, SkillPack skill = null)
    {
        PieceController body = null, foot = null;
        float nearest = float.PositiveInfinity, bestOffset = float.PositiveInfinity;
        foreach (var explosive in EnemyExplosiveTargets.Active)
        {
            var barrel = explosive.Piece;
            // 自爆无人机也有爆炸组件，仍按普通敌人选取。
            if (barrel != null && barrel.targetSprite != null && explosive.CanBeTriggered) Consider(barrel);
        }
        foreach (var device in SceneBattleDevice.Active)
            if (device != null) Consider(device);

        // 飞行单位可能挡住整只桶。底圈独立于上方的本体，多个底圈重合时选离准星最近的中心。
        if (foot != null)
        {
            if (direct != null && !direct.HasAimAnchor &&
                HitsDisc(direct, float.PositiveInfinity, out float offset) && offset < bestOffset) return direct;
            return foot;
        }
        // 保留直接点中的棋子，允许选取碰撞盒空白处露出的桶身。
        if (direct != null && (body == null || direct == body || direct.TargetSprite == null || direct.HitsBody(ray, out _)))
            return direct;
        return body;

        void Consider(PieceController piece)
        {
            if (!piece.CanPick) return;
            // 倾斜精灵可能穿入同层地板，只由上层地板阻挡。
            float limit = ground.HasValue && ground.Value.point.y > piece.transform.position.y + BattleRangeRules.SameLayerTolerance
                ? ground.Value.distance : float.PositiveInfinity;
            if (HitsDisc(piece, limit, out float offset) && offset < bestOffset)
            {
                if (caster != null && !SkillTargeting.IsValid(caster, piece, skill)) return;
                foot = piece;
                bestOffset = offset;
            }
            if (foot != null || !piece.HitsBody(ray, out float depth) || depth > limit || depth >= nearest) return;
            if (caster != null && !SkillTargeting.IsValid(caster, piece, skill)) return;
            body = piece;
            nearest = depth;
        }

        bool HitsDisc(PieceController piece, float limit, out float offset)
        {
            offset = 0f;
            var disc = piece.factionDisc;
            if (disc == null || !disc.enabled || !disc.gameObject.activeInHierarchy) return false;
            var center = disc.transform.position;
            var plane = new Plane(Vector3.up, center);
            if (!plane.Raycast(ray, out float distance) || distance > limit) return false;
            offset = (ray.GetPoint(distance) - center).sqrMagnitude;
            return offset <= piece.TargetRadius * piece.TargetRadius;
        }
    }
}
