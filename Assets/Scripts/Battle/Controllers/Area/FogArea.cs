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

    private float delay = 0.8f;
    internal Sequence Fade { get; private set; }

    private void OnDisable()
    {
        Fade?.Kill();
        Fade = null;
    }

    /// <summary>
    /// 关闭迷雾效果
    /// </summary>
    public override void TriggerAction(PieceController piece = null)
    {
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
        if (hightlightEffect != null)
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