using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>给普通按钮和开关补充交互音。高级按钮与有专用回调的点击保留原有发声入口。</summary>
[DisallowMultipleComponent]
public sealed class ButtonSound : MonoBehaviour, IPointerEnterHandler, IPointerClickHandler, ISubmitHandler
{
    private Selectable control;
    private Button button;
    private bool businessClick;
    private bool nodeHover;

    // 加点与装卸只有成功后才发声，不依赖实例名称或监听注册顺序。
    internal static void UseBusinessClick(Button target)
    {
        if (!target.TryGetComponent<ButtonSound>(out var sound))
            sound = target.gameObject.AddComponent<ButtonSound>();
        sound.businessClick = true;
    }

    internal static void Play(AudioCueType cue)
    {
        var gm = GM.Ins;
        if (gm != null && gm.AM != null) gm.AM.PlayAudio(cue);
    }

    private void Awake()
    {
        control = GetComponent<Selectable>();
        button = control as Button;
        if (button == null) return;
        // 地图节点的父级在首次展开时已经发声，子图标不再叠加悬停音。
        for (int i = 0; i < button.onClick.GetPersistentEventCount(); i++)
            if (button.onClick.GetPersistentTarget(i) is 任务节点) nodeHover = true;
        button.onClick.AddListener(Click);
    }

    private void OnDestroy()
    {
        if (button != null) button.onClick.RemoveListener(Click);
    }

    /// <summary>沿用 Selectable 的禁用和父级 CanvasGroup 判定。</summary>
    public void OnPointerEnter(PointerEventData data)
    {
        if (!nodeHover && control.IsActive() && control.IsInteractable()) Play(AudioCueType.Hover);
    }

    // 开关只响应用户操作，刷新设置或恢复存档时的赋值不发声。
    public void OnPointerClick(PointerEventData data)
    {
        if (data.button == PointerEventData.InputButton.Left) OnSubmit(data);
    }

    public void OnSubmit(BaseEventData data)
    {
        if (control is Toggle && control.IsActive() && control.IsInteractable()) Play(AudioCueType.Click);
    }

    private void Click()
    {
        // Button 已校验输入。业务回调可能在本次点击中关闭窗口，不能再用窗口可见性过滤。
        if (businessClick) return;
        var events = button.onClick;
        bool close = false;
        for (int i = 0; i < events.GetPersistentEventCount(); i++)
        {
            var method = events.GetPersistentMethodName(i);
            var target = events.GetPersistentTarget(i);
            if (target is SidePanel || target is TutorialUI) return;
            if (method == "Close" || method == "ClosePanel") close = true;
        }

        switch (name)
        {
            case "Confirm":
            case "ConfirmDeployment":
            case "Apply":
                Play(AudioCueType.Confirm);
                return;
            case "Cancel":
            case "AVGCancelButton":
                Play(AudioCueType.Cancel);
                return;
            case "Close":
            case "close":
            case "Back":
            case "Resume":
            case "Quit":
                Play(AudioCueType.Close);
                return;
        }
        Play(close ? AudioCueType.Close : AudioCueType.Click);
    }
}
