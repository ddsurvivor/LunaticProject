using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

public class 任务节点 : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    public bool 是主线;
    [LabelText("图标序号")]public int iconIndex;
    public Sprite[] 按钮节点图片;
    public Sprite selectedNodeSprite;
    public Vector2 nodeIconSize;
    public string[] 前置任务要求;
    public int[] 前置任务进度要求;
    [TextArea]
    public string missionDes;
    
    // 详细信息
    public GameObject detialInfoPanel;
    public Image detialInfoIcon;
    //public Text 任务名称Text;
    public Text titleText;
    public Text nameText;
    public Text descText;
    //public Button 接受任务Button;


    //public Sprite[] icons = new Sprite[3];
    public Image icon;
    public GameObject smallPanel;
    private static readonly Dictionary<int, 任务节点> expandedByScene = new(); // 每个场景只保留一个展开节点。
    public bool isShowDetialInfo;
    public Image arrow;
    public GameObject button;
    private Vector3 buttonOriginalPos;
    public GameObject closeBtn;
    
    private void OnDisable()
    {
        if (isShowDetialInfo) CollapseDetail();
    }

    private void Start()
    {
        smallPanel.SetActive(false);
        detialInfoPanel.SetActive(false);
        buttonOriginalPos = button.transform.localPosition;
        RefreshNodeIcon();
    }


    public void OnClick()
    {
        //detialInfoPanel.SetActive(true);
        //任务描述Text.text = missionDes;
        // 原逻辑：点击节点展开详情。暂时改为鼠标移入时展开，恢复时取消下一行注释。
        // ShowDetialInfo();
    }

    /// <summary>仅在当前节点详情展开完成后启动剧情。</summary>
    public void OnClickStart()
    {
        if (!isShowDetialInfo || IsDetailAnimating) return;
        大地图System.instance.开始剧情 (name.Replace("(Clone)",""));
        // 记录打开的剧本名称，保持存档引用一致。
        if (GM.Ins != null && GM.Ins.PLAYERPROFILE != null)
            GM.Ins.PLAYERPROFILE.currentStoryId = titleText.text;
    }

    /// <summary>按任务进度刷新节点可见性与当前图标。</summary>
    public void UpdateState()
    {
        RefreshNodeIcon();
        //GetComponentInChildren<Text>().text = gameObject.name.Replace("(Clone)","");
        
        if (前置任务要求.Length!=前置任务进度要求.Length)
        {
            Debug.LogError("任务要求数量与任务进度要求数量不相同!");
        }
        if(GM.Ins.PLAYERPROFILE.获取任务进度( gameObject.name.Replace("(Clone)",""))>=1)
        {
            //Debug.Log($"当前节点已完成则不显示{gameObject.name}");
            // 
            gameObject.SetActive(false);
            //GetComponent<Button>().enabled = false;
            return;
        }
        for (int i = 0; i < 前置任务要求.Length; i++)
        {
            int i1 = i;
            
            if (GM.Ins.PLAYERPROFILE.获取任务进度(前置任务要求[i1])<前置任务进度要求[i1])
            {
                //Debug.Log($"{name}不符合任务要求{前置任务要求[i1]}进度{前置任务进度要求[i1]}");
                gameObject.SetActive(false);
                //GetComponent<Button>().enabled = false;
                return;
            }
            else
            {
                //Debug.Log($"符合任务要求{前置任务要求[i1]}进度{前置任务进度要求[i1]}");
                gameObject.SetActive(true);
                //GetComponent<Button>().enabled = true;
            }
        }
    }
    
    Sequence infoSequence;
    private bool IsDetailAnimating => infoSequence != null && infoSequence.IsActive() && infoSequence.IsPlaying();
    private void RefreshNodeIcon()
    {
        // 详情展开时刷新任务进度也要保留选中态，缺失的自定义图标回退到首项。
        Sprite normal = null;
        if (按钮节点图片 != null && 按钮节点图片.Length > 0)
        {
            if (iconIndex >= 0 && iconIndex < 按钮节点图片.Length)
                normal = 按钮节点图片[iconIndex];
            if (normal == null) normal = 按钮节点图片[0];
        }

        bool selected = isShowDetialInfo && selectedNodeSprite != null;
        icon.sprite = selected ? selectedNodeSprite : normal;
        if (nodeIconSize.x <= 0 || nodeIconSize.y <= 0)
        {
            icon.SetNativeSize();
            return;
        }

        // 选中图包含四角射线，按切图比例扩展外框以保持圆心和圆环大小。
        float scale = selected && normal != null ? selectedNodeSprite.rect.width / normal.rect.width : 1f;
        icon.rectTransform.sizeDelta = nodeIconSize * scale;
    }

    private void ShowDetialInfo()
    {
        if (IsDetailAnimating || isShowDetialInfo) return;
        int scene = gameObject.scene.handle;
        if (expandedByScene.TryGetValue(scene, out var previous) && previous != null)
            previous.CollapseDetail();
        expandedByScene[scene] = this;
        isShowDetialInfo = true;
        icon.transform.localScale = Vector3.one;
        RefreshNodeIcon();
        smallPanel.SetActive(false);
        detialInfoPanel.SetActive(true);
        descText.gameObject.SetActive(false);
        descText.text = missionDes;
        nameText.text = titleText.text;
        nameText.gameObject.SetActive(false);
        detialInfoIcon.fillAmount = 0f;
        arrow.fillAmount = 0f;
        //arrow.gameObject.SetActive(true);
        button.transform.localPosition = buttonOriginalPos;
        button.SetActive(false);
        closeBtn.SetActive(false);
        infoSequence = DOTween.Sequence();
        // 首先arrow填充变成1， 之后info icon 的填充变到1，之后文本激活，最后按钮向下移动100
        infoSequence.Append(arrow.DOFillAmount(1f, 0.3f).SetEase(Ease.OutCubic));
        infoSequence.Append(detialInfoIcon.DOFillAmount(1f, 0.3f).SetEase(Ease.OutCubic));
        infoSequence.AppendCallback(() =>
        {
            descText.gameObject.SetActive(true);
            nameText.gameObject.SetActive(true);
            closeBtn.SetActive(true);
            button.SetActive(true);
        });
        infoSequence.Append(button.transform.DOLocalMoveY(100, 0.3f).SetEase(Ease.OutBack).From());
        GM.Ins.AM.PlayAudio(AudioCueType.Expand);
    }
    /// <summary>展开动画结束后关闭详情并恢复当前任务的常态图标。</summary>
    public void CloseDetialInfo()
    {
        if (!isShowDetialInfo || IsDetailAnimating) return;
        CollapseDetail();
    }

    private void CollapseDetail()
    {
        // 悬停切换和节点停用可以中断动画，不能让旧回调重新显示按钮。
        infoSequence?.Kill();
        infoSequence = null;
        expandedByScene.Remove(gameObject.scene.handle);
        isShowDetialInfo = false;
        RefreshNodeIcon();
        icon.transform.localScale = Vector3.one;
        detialInfoPanel.SetActive(false);
        arrow.fillAmount = 0f;
    }

    /// <summary>移入新节点时立即收起同场景的旧详情。</summary>
    public void OnPointerEnter(PointerEventData eventData)
    {
        ShowDetialInfo();
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        // 移出后保留详情，方便移动到确认或取消按钮。
    }
}
