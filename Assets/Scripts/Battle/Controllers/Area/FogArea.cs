using System;
using DG.Tweening;
using UnityEngine;

/// <summary>
/// 迷雾交互行为
/// </summary>
public class FogArea : InteractArea
{
    public GameObject fogEffect;
    public GameObject hightlightEffect;
    [SerializeField] private SpriteRenderer interactionZone; // 可选的地面交互框，未设置时沿用普通交互距离。
    [SerializeField] private GameObject prerequisiteFog; // 前一段迷雾解除后才显示交互框。

    private float delay = 0.8f;
    internal Sequence Fade { get; private set; }

    internal bool HasInteractionZone => interactionZone != null;
    private bool ZoneOpen => isActiveAndEnabled && ableToTrigger && Fade == null &&
        (prerequisiteFog == null || !prerequisiteFog.activeInHierarchy) && fogEffect != null && fogEffect.activeInHierarchy;

    private void LateUpdate()
    {
        if (!HasInteractionZone) return;
        bool visible = ZoneOpen;
        if (interactionZone.enabled != visible) interactionZone.enabled = visible;
    }

    /// <summary>有站位框的门按棋子脚底和框的本地平面判定，菜单与扣费前共用。</summary>
    internal bool ContainsPlayer(Vector3 position)
    {
        if (!HasInteractionZone || !ZoneOpen || Mathf.Abs(position.y - interactionZone.transform.position.y) >= 1f) return false;
        var bounds = interactionZone.localBounds;
        var offset = interactionZone.transform.InverseTransformPoint(position) - bounds.center;
        return Mathf.Abs(offset.x) <= bounds.extents.x && Mathf.Abs(offset.y) <= bounds.extents.y;
    }

    private void OnDisable()
    {
        Fade?.Kill();
        Fade = null;
    }

    /// <summary>
    /// 提交一次开门，立即唤醒本组敌人，淡出结束后移除门和导航阻挡。
    /// </summary>
    public override void TriggerAction(PieceController piece = null)
    {
        // 门雾淡出期间不重新提交，避免重置开启计时及重复唤醒敌组。
        if (Fade != null) return;
        if (HasInteractionZone)
        {
            if (piece == null || !ContainsPlayer(piece.transform.position)) return;
            interactionZone.enabled = false;
            if (hightlightEffect != null) hightlightEffect.SetActive(false);
        }
        base.TriggerAction();
        // 淡出与关闭共用一条时间轴，聚能切入时保留各自剩余时间。
        Fade?.Kill();
        Fade = DOTween.Sequence().AppendInterval(delay);
        if (fogEffect != null)
            foreach (var renderer in fogEffect.GetComponentsInChildren<SpriteRenderer>())
                Fade.Insert(0, renderer.DOFade(0, delay).OnComplete(() =>
                {
                    if (renderer != null) renderer.gameObject.SetActive(false);
                }));
        Fade.OnComplete(() => { Fade = null; gameObject.SetActive(false); });
        BattleScene.Ins.BM.PauseWorldTween(Fade);

        BattleScene.Ins.BM.AIController.OnScanFog(fogEffect);
        piece?.interactAreas.Remove(this);
    }

    // 鼠标移入时显示高亮
    private void OnMouseEnter()
    {
        if (hightlightEffect != null && (!HasInteractionZone || ZoneOpen))
        {
            hightlightEffect.SetActive(true);
        }
    }

    private void OnMouseExit()
    {
        if (hightlightEffect != null)
        {
            hightlightEffect.SetActive(false);
        }
    }
}