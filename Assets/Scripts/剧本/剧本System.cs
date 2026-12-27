using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using OfficeOpenXml;
using UnityEngine;
using UnityEngine.UI;
using Random = UnityEngine.Random;
using DG.Tweening;
using Sirenix.OdinInspector;
using Sirenix.Utilities;


public partial class 剧本System : MonoBehaviour
{
    public static 剧本System instance;
    public List<GameObject> 已生成文本 = new List<GameObject>();
    public List<GameObject> 选项按钮 = new List<GameObject>();
    public GameObject Content;
    public GameObject 剧本预制体;
    public GameObject 剧本父物体Content;
    public Image BG, BG_black, SPEAKERBG, FULLCG, HALFCG;
    public Text 说话人TextObject;
    public float 起始生成偏移;
    public float 间隔;
    private int 已阅读 = 0;
    public static float Yoffset;
    public ScrollRect 进度条;
    public event Action 当文本更新时;
    public event Action 当检定开始时, 当检定结束时;
    public string 测试剧本;

    [Header("特效设置")] public float CG淡入淡出时间 = 0.5f;
    public RectTransform 震动目标;
    [Tooltip("与主目标同级、需要同步震动的前景层；对话框不加入此列表。")]
    public RectTransform[] 附加震动目标 = Array.Empty<RectTransform>();

    private string 储存的检定结果;
    public string[][] 已储存剧本;
    private string 当前事件 => 已储存剧本[已阅读][0];
    private string 当前说话人 => 已储存剧本[已阅读][1];
    private string 当前说话内容 => 已储存剧本[已阅读][2];
    private string[][] 记录上段剧情;

    int 语言偏移
    {
        get
        {
            switch (Center.Language)
            {
                case "CN":
                    return 0;
                case "EN":
                    return 1;
                case "JP":
                    return 2;
            }

            return 1;
        }
    }

    [SerializeField] [ReadOnly] private string curPartName;// 当前剧本名
    /// <summary>当前加载的剧本资源名；阅读器是否正在显示需另查对象状态。</summary>
    public string CurrentStoryName => curPartName;
    /// <summary>下一条待执行行的零基索引；正文已生成时可能指向其后一行。</summary>
    public int NextStoryLineIndex => 已阅读;
    /// <summary>当前剧本加载版本；重复播放同名资源也分配新的显示身份。</summary>
    public int StoryRunVersion { get; private set; }
    /// <summary>最近生成正文的源行；控制行不冒充已显示正文。</summary>
    public int PresentedLineIndex { get; private set; } = -1;

    public CheckDicePanel checkDicePanel;

    public Color choiceColor;
    public Color choiceSelectedColor = Color.gray;
    private List<string> choiceList = new List<string>();//存储选项的列表

    
    private string curBranchName = "";//当前分支名
    private bool isSkippingStory; // 批量跳过期间不启动正文音效，递归跳转共用此状态。

    private readonly List<StoryHistoryPanel.Entry> history = new List<StoryHistoryPanel.Entry>();
    private StoryHistoryPanel historyPanel;
    private bool HistoryOpen => historyPanel != null && historyPanel.gameObject.activeSelf;

    /// <summary>打开本轮剧情记录，保留当前播放模式和选项。</summary>
    public void OpenHistory()
    {
        if (!isActiveAndEnabled || IsReaderHiding || HistoryOpen) return;
        if (historyPanel == null)
            historyPanel = Instantiate(Resources.Load<StoryHistoryPanel>("UI/StoryHistoryPanel"), transform, false);
        historyPanel.Show(history, curPartName);
    }

    private void RecordLine(string speaker, string text, bool choice = false)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        // 表格中的正文保留了说话人前缀，记录列表已单列姓名。
        if (!string.IsNullOrEmpty(speaker) && text.StartsWith(speaker + ":", StringComparison.Ordinal))
            text = text.Substring(speaker.Length + 1).TrimStart();
        history.Add(new StoryHistoryPanel.Entry(curPartName, speaker, text, choice));
    }

    public void 设置新剧本(string t)
    {
        if (historyPanel != null) historyPanel.Close();
        history.Clear();
        RestoreReaderVisibility();
        刷新();
        curPartName = t;
        StoryRunVersion++;
        已储存剧本 = 读取表格数据(t, Center.Languageint);
        记录上段剧情 = 已储存剧本;
        RecordReadingStory(t);
    }

    public void Awake()
    {
        instance = this;
        if (测试剧本.Length > 1)
        {
            已储存剧本 = 读取表格数据(测试剧本, Center.Languageint);
            Debug.LogError("剧本测试中");
        }

        刷新();
    }

    public void 刷新()
    {
        已阅读 = 0;
        PresentedLineIndex = -1;
        isWaitingForChoice = false;
        currentTypewriter = null;
        ResetCGLogMode();
        autoPlayElapsed = 0f;
        选项按钮.Clear();
        清空文本();
    }


    void 清空文本()
    {
        foreach (var VARIABLE in 已生成文本)
        {
            if (VARIABLE != null)
            {
                Destroy(VARIABLE.gameObject);
            }
        }

        Yoffset = 起始生成偏移;
        if (Content != null)
            Content.GetComponent<RectTransform>()
                .SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 起始生成偏移);
    }

    private bool IsGiftStory => curPartName == "PR3-1-1-A-1" || curPartName == "PR3-1-1-A-2";
    private bool WaitingForGift => IsGiftStory && 大地图System.instance != null &&
        大地图System.instance.inventoryPanel != null && 大地图System.instance.inventoryPanel.IsGiftLessonOpen;

    [ContextMenu("下一句")]
    public void Next()
    {
        if (WaitingForGift || HistoryOpen || readerAudioStopped || !isActiveAndEnabled || IsReaderHiding || isWaitingForChoice || 已储存剧本 == null) return;
        autoPlayElapsed = 0f;
        进度条.normalizedPosition = new Vector2(0, -1f);
        if (已阅读 >= 已储存剧本.Length)
        {
            ReturnToScene();
            return;
        }

        // CHOICE 会生成选项并自行推进游标，不能再生成后续正文或额外推进一行。
        if (当前说话内容.Contains(Center.Tag_notspawn) ||
            (!string.IsNullOrEmpty(当前事件) && 当前事件.Contains(Center.Command_Choice)))
        {
            RunBranchCommands(当前事件, 已阅读 + 2, false);
            return;
        }

        currentTypewriter = null;
        当文本更新时?.Invoke();

        PlayStorySound("Key");
        int version = questJumpVersion;
        进行指令(当前事件);
        if (version != questJumpVersion || !isActiveAndEnabled || IsReaderHiding) return;
        生成剧本预制体();
        已阅读++;
        进度条.normalizedPosition = new Vector2(0, -1f);
    }

    /// <summary>跳过一行正文并保留其指令副作用；选项和控制行交回正常推进入口。</summary>
    public void SkipNext()
    {
        if (WaitingForGift || readerAudioStopped || isWaitingForChoice || 已储存剧本 == null || 已阅读 >= 已储存剧本.Length - 1)
            return;

        // 在商店行之前停止快跳，由 Next 正常打开教学并显示同一行对白。
        if (IsGiftStory && 当前事件?.Contains(Center.Command_Shop) == true) return;

        // 保留指令行，由 OnClickSkip 退出循环后通过 Next 正常执行并显示选项。
        if (当前说话内容.Contains(Center.Tag_notspawn) ||
            (!string.IsNullOrEmpty(当前事件) && 当前事件.Contains(Center.Command_Choice)))
            return;

        var script = 已储存剧本;
        int line = 已阅读;
        // 检定、变量及奖励仍按原顺序执行，否则后续 IF 会缺少分支依据。
        进行指令(当前事件);
        if (已储存剧本 == script && 已阅读 == line && isActiveAndEnabled && !IsReaderHiding &&
            !isWaitingForChoice && !GM.Ins.IsTransitioning)
            已阅读++;
    }

    /// <summary>停止旧音效并静默跳过正文，保留剧情状态与音乐指令，遇到选项或场景切换时停止。</summary>
    public void OnClickSkip(int num = 0)
    {
        if (WaitingForGift || HistoryOpen || readerAudioStopped || isSkippingStory || !isActiveAndEnabled || IsReaderHiding || isWaitingForChoice || GM.Ins.IsTransitioning ||
            已储存剧本 == null || 已阅读 >= 已储存剧本.Length) return;
        StopAutoPlay();//停止自动播放
        Debug.Log($"跳过{已储存剧本.Length - 已阅读}条剧本，遇到选项时停止");
        // 先取消当前及待加载的音效；跳过仍执行剧情状态和音乐指令。
        GM.Ins.AM.StopAll();
        isSkippingStory = true;
        try
        {
            int skipCount = 已储存剧本.Length - 已阅读 - num;
            for (int i = 0; i < skipCount; i++)
            {
                var previousScript = 已储存剧本;
                int previousLine = 已阅读;
                SkipNext();
                // 跳转已经显示了新剧本首句，旧循环不能继续消费新剧本或重复执行离场指令。
                if (已储存剧本 != previousScript || !isActiveAndEnabled || IsReaderHiding ||
                    isWaitingForChoice || GM.Ins.IsTransitioning) return;
                if (已阅读 == previousLine) break;
            }
        }
        finally
        {
            isSkippingStory = false;
        }

        // 只执行一次停止处的内容；CHOICE 会进入等待选择状态，不再跳过选项行。
        Next();
    }

    private void PlayStorySound(string audioName, int loop = -1)
    {
        if (readerAudioStopped || isSkippingStory || !isActiveAndEnabled || IsReaderHiding || GM.Ins.IsTransitioning) return;
        GM.Ins.AM.播放音效(audioName, loop);
    }


    public GameObject 生成剧本预制体()
    {
        if (isCGLogMode && !isWaitingForChoice)
        {
            if (!当前说话内容.Contains(Center.Tag_notspawn))
            {
                string caption = 当前说话内容.Contains(Center.Tag_checkview) ? 储存的检定结果 : 当前说话内容;
                ShowCGLogText(caption);
                PresentedLineIndex = 已阅读;
            }
            return null;
        }
        //   Debug.Log("调用生成");
        if (已阅读 > 0 && 当前说话内容 == 已储存剧本[已阅读 - 1][2])
        {
            return null;
        }

        if (当前说话内容.Contains(Center.Tag_notspawn))
        {
            return null;
        }

        GameObject go = Instantiate(剧本预制体, 剧本父物体Content.transform);
        Yoffset += 间隔;
        go.transform.GetComponent<RectTransform>().anchoredPosition = new Vector2(0, -Yoffset);
        string 文本 = 当前说话内容;
        if (文本.Contains(Center.Tag_checkview))
        {
            文本 = 储存的检定结果;
        }

        currentTypewriter = go.GetComponent<打字机>();
        // 选项先收缩文字区域，再排版和计算高度，避免换行后遮挡下一条。
        Yoffset += currentTypewriter.初始化(文本, isWaitingForChoice);
        说话人TextObject.text = 当前说话人;
        if (!isWaitingForChoice) RecordLine(当前说话人, 文本);
        Content.GetComponent<RectTransform>()
            .SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, Yoffset);

        已生成文本.Add(go);
        PresentedLineIndex = 已阅读;
        return go;
    }

    /// <summary>
    /// 从 Story 资源读取 Excel，并提取当前语言的剧情内容。
    /// </summary>
    public string[][] 读取表格数据(string 文件名, int 语言偏移) => ReadStoryRows(文件名, 语言偏移, true);

    private static string[][] ReadStoryRows(string 文件名, int 语言偏移, bool recordChapter)
    {
        string resourcePath = "Story/" + 文件名;
        TextAsset 剧本资源 = Resources.Load<TextAsset>(resourcePath);
        if (剧本资源 == null)
        {
            Debug.LogError($"没有找到剧本 {文件名}，请检查 Assets/Resources/{resourcePath}.bytes。");
            return null;
        }

        // bytes 中保留原始 Excel 内容，无需写入临时文件。
        using (var stream = new MemoryStream(剧本资源.bytes))
        using (var 包 = new ExcelPackage(stream))
        {
            int 总行数 = 0;
            try
            {
                ExcelWorksheet 工作表 = 包.Workbook.Worksheets[1];
                // 空白模板没有 Dimension，校验时按零条指令处理。
                if (工作表?.Dimension == null) return Array.Empty<string[]>();
                总行数 = 工作表.Dimension.End.Row;

                // 获取工作表的总行数


                // 初始化结果数组，从第二行开始读取
                string[][] 数据 = new string[总行数 - 1][];

                for (int i = 2; i <= 总行数; i++) // 从第二行开始
                {
                    数据[i - 2] = new string[3]; // 初始化每行的数据

                    数据[i - 2][0] = 工作表.Cells[i, 1].Text; // 事件

                    // 根据语言偏移获取合并后的内容
                    string 合并内容 = 工作表.Cells[i, 2 + 语言偏移].Text;

                    // 找到冒号并分割
                    int 冒号位置 = 合并内容.IndexOf(':');
                    if (冒号位置 != -1)
                    {
                        数据[i - 2][1] = 合并内容.Substring(0, 冒号位置).Trim(); // 说话人
                        数据[i - 2][2] = 合并内容;
                    }
                    else
                    {
                        数据[i - 2][1] = "";
                        数据[i - 2][2] = 合并内容;
                    }
                }
                if (recordChapter && GM.Ins != null && GM.Ins.PLAYERPROFILE != null)
                    GM.Ins.PLAYERPROFILE.RecordScriptChapter(文件名);
                return 数据;
            }
            catch (IndexOutOfRangeException)
            {
                Debug.LogError($"剧本 {文件名} 缺少工作表，请检查 Assets/Resources/{resourcePath}.bytes。");
            }

            return null;
        }
    }

    public void LoadImage(string imageName, Image targetimg)
    {
        Texture2D texture = Resources.Load<Texture2D>("CG/" + imageName);

        if (texture == null)
        {
            Debug.LogError("无法加载图片: " + imageName);
            return;
        }

        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height)
            , new Vector2(0.5f, 0.5f));
        targetimg.sprite = sprite;
    }

    /// <summary>
    /// 加载图片（带淡入淡出效果）
    /// </summary>
    /// <param name="targetimg"></param>
    /// <param name="fadeType">淡入淡出类型：0=无效果, 1=淡入, 2=淡出, 3=淡出后淡入</param>
    /// <param name="duration">淡入淡出时间（秒），-1表示使用默认时间</param>
    /// <param name="imageName"></param>
    public void LoadImageWithFade(string imageName, Image targetimg, int fadeType = 3
        , float duration = -1)
    {
        if (FULLCG.gameObject.activeInHierarchy && !cgLogFadingOut)
            FULLCG.transform.parent.gameObject.SetActive(false);
        if (HALFCG.gameObject.activeInHierarchy)
            HALFCG.transform.parent.gameObject.SetActive(false);
        if (duration < 0)
        {
            duration = CG淡入淡出时间;
        }

        Texture2D texture = Resources.Load<Texture2D>("CG/" + imageName);

        if (texture == null)
        {
            Debug.LogWarning("无法加载图片: " + imageName);
            return;
        }

        Sprite sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height)
            , new Vector2(0.5f, 0.5f));
        targetimg.gameObject.SetActive(true);
        // 根据淡入淡出类型执行不同的效果
        switch (fadeType)
        {
            case 0: // 无效果，直接切换
                targetimg.sprite = sprite;
                break;

            case 1: // 仅淡入
                targetimg.sprite = sprite;
                targetimg.color = new Color(1, 1, 1, 0);
                targetimg.DOFade(1f, duration).SetUpdate(UseUnscaledTime);
                break;

            case 2: // 仅淡出
                targetimg.DOFade(0f, duration).SetUpdate(UseUnscaledTime).OnComplete(() =>
                {
                    targetimg.sprite = sprite;
                    targetimg.color = new Color(1, 1, 1, 1);
                });
                break;

            case 3: // 淡出后淡入（默认）
                targetimg.DOFade(0f, duration / 2).SetUpdate(UseUnscaledTime).OnComplete(() =>
                {
                    targetimg.sprite = sprite;
                    targetimg.DOFade(1f, duration / 2).SetUpdate(UseUnscaledTime);
                });
                break;
        }
    }

    public Text logText;
    public void ShowText(string str, float fadeDuration, float displayDuration)
    {
        logText.color = new Color(logText.color.r, logText.color.g, logText.color.b, 0f); // 初始透明度为0
        logText.gameObject.SetActive(true);
        logText.text = str;
        Sequence fadeTweener = DOTween.Sequence().SetUpdate(UseUnscaledTime);
        //fadeTweener.AppendInterval(startDelay);
        fadeTweener.Append(logText.DOFade(1f, fadeDuration).SetEase(Ease.Linear));
        fadeTweener.AppendInterval(displayDuration);
        fadeTweener.Append(logText.DOFade(0f, fadeDuration));
        fadeTweener.AppendCallback(() => logText.gameObject.SetActive(true));
    }

    [Button("切换下一个差分")]
    public void OnClickRest()
    {
        // 重置状态
        Debug.Log("进行差分切换");
        // 推进日期
        大地图System.instance.GetDaytimeSystem()?.CostDaytime(1);
    }

    


    // ====== Test ======= //
    [Button("测试Log")]
    public void TestLog(string log)
    {
        大地图System.instance.开始剧情(log);
    }

    [Button("测试指令")]
    public void TestCommand(string command)
    {
        进行指令(command);
    }
    
    
    
}
