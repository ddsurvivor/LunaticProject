using UnityEngine;
using UnityEngine.UI;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;

public class CheckDicePanel : MonoBehaviour
{
    private bool UseUnscaledTime => GetComponentInParent<剧本System>()?.UseUnscaledTime == true;
    private object WaitForDiceSeconds(float seconds) => UseUnscaledTime
        ? (object)new WaitForSecondsRealtime(seconds) : new WaitForSeconds(seconds);
    public bool IsRolling { get; private set; }
    /// <summary>覆盖滚动和结果停留两阶段，未能启动或停用时立即解除战斗等待。</summary>
    public bool IsPresenting { get; private set; }
    private void OnDisable()
    {
        StopAllCoroutines();
        IsRolling = IsPresenting = false;
    }
    [Header("骰子六面图片")] public Sprite[] diceSprites; // 0-5分别代表1-6点
    public RectTransform bgPanel;// 背景
    private const float WidthPerDie = 900f; // 底板为每颗骰子预留的局部宽度。
    private RectTransform diceRoot;
    private Vector3 originalScale; // 每次从预制体比例重新计算，避免重复缩小。

    //[Header("判定结果图片")]
    //public Sprite successSprite;
    //public Sprite failSprite;


    [Header("判定结果UI")] public GameObject success;

    public GameObject fail;
    [Header("滚动动画设置")] public float rollDuration = 1.0f; // 滚动总时长
    public float rollSpeed = 0.1f; // 每次切换图片间隔
    public float closeDelay = 3f; // 显示结果后自动关闭的延迟时间

    [Header("骰子UI对象（场景预放置）")] public List<Image> diceImages = new List<Image>();

    //public GameObject blur;
    
    public Image checkSuccess;// 检定成功
    public Image checkFail;// 检定失败

    public AudioClip rollSound; // 滚动音效
    public AudioClip successSound; // 成功音效
    public AudioClip failSound; // 失败音效

    /// <summary>
    /// 展示骰子检定结果
    /// </summary>
    /// <param name="diceCount">骰子数量</param>
    /// <param name="diceResult">每个骰子的结果（1-6）</param>
    /// <param name="isSuccess">是否判定成功</param>
    public void ShowResult(int diceCount, int[] diceResult, bool isSuccess)
    {
        StopAllCoroutines();
        IsRolling = IsPresenting = false;
        gameObject.SetActive(true);
        // 隐藏父节点或缺失骰面时跳过展示，已掷出的结果仍可结算。
        if (!isActiveAndEnabled || diceCount <= 0 || diceResult == null || diceResult.Length < diceCount ||
            diceSprites == null || diceSprites.Length == 0 || System.Array.Exists(diceSprites, face => face == null) ||
            diceImages == null || diceImages.Count < diceCount || diceImages.Exists(image => image == null) ||
            bgPanel == null || success == null || fail == null)
        {
            gameObject.SetActive(false);
            return;
        }
        success.gameObject.SetActive(false);
        fail.gameObject.SetActive(false);
        // 隐藏所有骰子对象
        for (int i = 0; i < diceImages.Count; i++)
        {
            diceImages[i].gameObject.SetActive(i < diceCount);
        }

        if (diceRoot == null)
        {
            diceRoot = diceImages[0].transform.parent as RectTransform;
            if (diceRoot == null)
            {
                gameObject.SetActive(false);
                return;
            }
            originalScale = bgPanel.localScale;
        }
        diceRoot.gameObject.SetActive(true);
        // 布局组宽度也要随数量增长，否则超出原宽度的骰子只向右排。
        float rowWidth = WidthPerDie * diceCount;
        diceRoot.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, rowWidth);
        bgPanel.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, rowWidth);
        FitDiceRow();
        PlaySound(rollSound);
        StartCoroutine(RollDiceCoroutine(diceCount, diceResult, isSuccess));
    }

    private static void PlaySound(AudioClip clip)
    {
        if (clip == null) return;
        var camera = Camera.main;
        if (camera != null) AudioSource.PlayClipAtPoint(clip, camera.transform.position);
    }

    private void OnRectTransformDimensionsChange()
    {
        if (diceRoot != null && bgPanel != null && isActiveAndEnabled) FitDiceRow();
    }

    private void FitDiceRow()
    {
        // 剧情阅读器的骰子偏左，以较近的边界限制整排宽度。
        var bounds = ((RectTransform)transform).rect;
        float center = bgPanel.localPosition.x;
        float available = 2f * Mathf.Min(center - bounds.xMin, bounds.xMax - center);
        float width = bgPanel.rect.width * originalScale.x;
        if (available <= 0f || width <= 0f) return;

        float factor = Mathf.Min(1f, available * 0.96f / width);
        diceRoot.localScale = bgPanel.localScale = originalScale * factor;
    }

    private IEnumerator RollDiceCoroutine(int diceCount, int[] diceResult, bool isSuccess)
    {
        IsRolling = IsPresenting = true;
        try
        {
            // 非法时长或零间隔不能让战斗一直等待骰子。
            float interval = rollSpeed >= 0.001f && !float.IsInfinity(rollSpeed) ? rollSpeed : 0.1f;
            float duration = float.IsInfinity(rollDuration) ? 1f : rollDuration;
            for (float timer = 0f; timer < duration; timer += interval)
            {
                for (int i = 0; i < diceCount; i++)
                    diceImages[i].sprite = diceSprites[Random.Range(0, diceSprites.Length)];
                yield return WaitForDiceSeconds(interval);
            }

            for (int i = 0; i < diceCount; i++)
            {
                int face = Mathf.Clamp(diceResult[i] - 1, 0, diceSprites.Length - 1);
                diceImages[i].sprite = diceSprites[face];
            }

            success.SetActive(isSuccess);
            fail.SetActive(!isSuccess);
            PlaySound(isSuccess ? successSound : failSound);
            if (BattleScene.Ins != null)
                BattleScene.Ins.UM?.ShowCheckResult(isSuccess);
            else if (checkSuccess != null && checkFail != null)
                ShowCheckResult(isSuccess);

            IsRolling = false;
            if (closeDelay > 0f && !float.IsInfinity(closeDelay)) yield return WaitForDiceSeconds(closeDelay);
        }
        finally
        {
            IsRolling = IsPresenting = false;
            if (isActiveAndEnabled) gameObject.SetActive(false);
        }
    }

    public void ShowCheckResult(bool success)
    {
        // 显示检定结果对应图片，并进行淡入淡出
        Image img = success ? checkSuccess : checkFail;
        img.color = new Color(img.color.r, img.color.g, img.color.b, 0);
        img.gameObject.SetActive(true);
        Sequence seq = DOTween.Sequence().SetUpdate(UseUnscaledTime);
        seq.Append(img.DOFade(1, 0.2f));
        seq.AppendInterval(1f);
        seq.Append(img.DOFade(0, 0.5f));
        seq.OnComplete(() => img.gameObject.SetActive(false));
    }
}
