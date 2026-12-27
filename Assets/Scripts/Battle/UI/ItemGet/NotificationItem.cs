using System.Collections;
using UnityEngine;

[RequireComponent(typeof(CanvasGroup))]
public class NotificationItem : MonoBehaviour
{
    [SerializeField]private CanvasGroup canvasGroup;
    [SerializeField]private ItemGetPanel panel;
    private System.Action<NotificationItem> onCompleteCallback;

    /// <summary>复用池中面板显示物品，取消前一次动画及回收回调。</summary>
    public void Initialize(ItemPack itemPack, System.Action<NotificationItem> onComplete)
    {
        //canvasGroup = GetComponent<CanvasGroup>();
        //panel = GetComponent<ItemGetPanel>();
        panel.ShowPanel(itemPack);
        StartSequence(onComplete);
    }

    /// <summary>复用池中面板显示组件，取消前一次动画及回收回调。</summary>
    public void Initialize(ComponentData componentData, System.Action<NotificationItem> onComplete)
    {
        panel.ShowPanel(componentData);
        StartSequence(onComplete);
    }
    /// <summary>复用经验面板显示属性变化，回收前不拦截世界输入。</summary>
    public void Initialize(string characterName, string expAmount, System.Action<NotificationItem> onComplete)
    {
        gameObject.SetActive(true);

        // 1. 设置文本（例如："阿尔托莉雅 获得了 450 经验值"）
        // 具体的 UI 组件名请根据你实际的组件替换（比如 titleText, countText 等）
        panel.itemNameText.text = characterName;
        panel.itemDescText.text = expAmount; 

        // 2. 如果有图标，可以换成固定的“经验值/星星”图标
        // itemIcon.sprite = expSprite; 

        // 3. 执行现有的动画及回收逻辑
        // 比如：StartCoroutine(AnimateAndReturn(onComplete));
        StartSequence(onComplete);
    }

    private void StartSequence(System.Action<NotificationItem> onComplete)
    {
        StopAllCoroutines();
        canvasGroup = canvasGroup != null ? canvasGroup : GetComponent<CanvasGroup>();
        canvasGroup.blocksRaycasts = false; canvasGroup.interactable = false;
        foreach (var graphic in GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) graphic.raycastTarget = false;
        onCompleteCallback = onComplete;
        gameObject.SetActive(true);
        StartCoroutine(AnimateRoutine());
    }

    private IEnumerator AnimateRoutine()
    {
        // 1. 淡入 (0.2秒)
        canvasGroup.alpha = 0;
        float elapsed = 0;
        while (elapsed < 0.2f)
        {
            elapsed += Time.unscaledDeltaTime;
            canvasGroup.alpha = Mathf.Lerp(0, 1, elapsed / 0.2f);
            yield return null;
        }
        canvasGroup.alpha = 1;

        // 剧情快跳可能在首条经验提示开始后立即开店，遮挡期间不消耗可见时长。
        float remaining = 1.5f;
        while (remaining > 0f)
        {
            yield return null;
            if (!NotificationManager.CoveredByShop) remaining -= Time.unscaledDeltaTime;
        }

        // 3. 淡出 (0.3秒)
        elapsed = 0;
        while (elapsed < 0.3f)
        {
            elapsed += Time.unscaledDeltaTime;
            canvasGroup.alpha = Mathf.Lerp(1, 0, elapsed / 0.3f);
            yield return null;
        }

        // 4. 动画结束，触发回收
        var callback = onCompleteCallback;
        gameObject.SetActive(false);
        callback?.Invoke(this);
    }
    private void OnDisable() { StopAllCoroutines(); onCompleteCallback = null; }
}