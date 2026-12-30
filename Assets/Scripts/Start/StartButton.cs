using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class StartButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
    IPointerDownHandler, IPointerUpHandler, IPointerClickHandler
{
    [SerializeField] private Text buttonText;
    [SerializeField] private Text caption;
    [SerializeField] private Image background;
    [SerializeField] private Sprite hoverSprite;
    [SerializeField] private Sprite pressedSprite;
    [SerializeField] private UnityEvent onPointerUp;

    private bool hovered;
    private bool pressed;

    private void OnDisable()
    {
        hovered = pressed = false;
        RefreshVisual();
    }

    /// <summary>指针移入时显示悬浮或拖回后的按下状态。</summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        if (!hovered) ButtonSound.Play(AudioCueType.Hover);
        hovered = true;
        RefreshVisual();
    }

    /// <summary>指针移出时恢复常态。</summary>
    public void OnPointerExit(PointerEventData eventData)
    {
        hovered = false;
        RefreshVisual();
    }

    /// <summary>主键按下时显示琥珀色按钮。</summary>
    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        pressed = true;
        RefreshVisual();
    }

    /// <summary>释放时清除按压效果，拖出按钮松开也会触发此事件。</summary>
    public void OnPointerUp(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        pressed = false;
        RefreshVisual();
    }

    /// <summary>仅在同一按钮完成主键点击后执行原菜单回调。</summary>
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button == PointerEventData.InputButton.Left)
        {
            ButtonSound.Play(AudioCueType.Click);
            onPointerUp.Invoke();
        }
    }

    private void RefreshVisual()
    {
        // 常态沿用场景 Image 的底图，避免切换状态时丢失原图。
        bool active = hovered && pressed;
        background.overrideSprite = active ? pressedSprite : hovered ? hoverSprite : null;
        buttonText.color = active ? new Color32(245, 166, 35, 255)
            : hovered ? new Color32(239, 233, 209, 255) : new Color32(192, 186, 166, 255);
        caption.color = active ? buttonText.color : hovered
            ? new Color32(94, 129, 180, 255) : new Color32(70, 97, 130, 255);
    }
}
