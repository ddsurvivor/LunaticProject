using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public class TutorialUI : MonoBehaviour
{
    public TutorialDatabaseSO database;
    [Header("UI组件引用")]
    public Image displayImage;
    public Text displayText;
    public Text inforText;
    public Button prevBtn;
    public Button nextBtn;
    public GameObject completeBtn;

    [SerializeField] private RectTransform window;
    [SerializeField] private Text heading;
    [SerializeField] private GameObject illustrationFrame;
    [SerializeField] private Text textOnly;
    [SerializeField] private Text pageCountLabel;
    [SerializeField] private Image[] pageBars; // 超出预置段数时只显示数字页码。

    private List<TutorialPage> _pages;
    private int _currentIndex;
    private string _currentLevelName;
    private System.Action transientCompletion; // 关卡提示不写入已读存档，关闭后交还流程控制器。
    private bool _isBattleStart = false; // 是否在战斗开始时显示教程

    /// <summary>只读教程显示身份；同一教程再次打开时产生新版本，不能复用旧页覆盖。</summary>
    public int PresentationVersion { get; private set; }
    public string TutorialId => _currentLevelName;
    public int CurrentPageIndex => _currentIndex;
    public int PageCount => _pages?.Count ?? 0;
    public bool IsTransient => transientCompletion != null;
    /// <summary>当前页的文本和必需图片已绑定；实际画面呈现仍须由渲染帧或截图验证。</summary>
    public bool IsPageReady
    {
        get
        {
            if (!isActiveAndEnabled || _currentIndex < 0 || _currentIndex >= PageCount) return false;
            var page = _pages[_currentIndex];
            var body = page.image == null ? textOnly : inforText;
            return displayText != null && displayText.text == page.title &&
                body != null && body.isActiveAndEnabled && body.text == page.description &&
                (page.image == null || displayImage != null && displayImage.isActiveAndEnabled && displayImage.sprite == page.image);
        }
    }

    private void OnRectTransformDimensionsChange() => FitWindow();

    private void FitWindow()
    {
        if (window == null) return;
        var size = ((RectTransform)transform).rect.size;
        // 窗口在窄屏画布内等比缩小，遮罩始终覆盖整个画布。
        float scale = Mathf.Min(1f, Mathf.Min(size.x / 1520f, size.y / 900f));
        window.localScale = Vector3.one * scale;
    }

    /// <summary>按剧情指令指定的编号打开教学。</summary>
    public void Show(string levelName)
    {
        // 使用接口获取教程数据
        TutorialData data = database.GetTutorial(levelName);
        if (data != null)
        {
            this.Show(data, levelName);
        }
    }

    /// <summary>
    /// 显示教程（使用新的 TutorialData 类型）
    /// </summary>
    public void Show(TutorialData data, string levelName, bool battleStart = false)
    {
        if (data == null || data.pages.Count == 0) return;

        transientCompletion = null;
        _currentLevelName = levelName;
        _pages = data.pages;
        _currentIndex = 0;
        PresentationVersion++;
        heading.text = BattleScene.Ins != null ? "战斗教学" : "操作教学";
        gameObject.SetActive(true);
        FitWindow();
        UpdatePage();
        _isBattleStart = battleStart;
    }

    private void UpdatePage()
    {
        TutorialPage page = _pages[_currentIndex];
        bool illustrated = page.image != null;
        illustrationFrame.SetActive(illustrated);
        inforText.gameObject.SetActive(illustrated);
        textOnly.gameObject.SetActive(!illustrated);
        var body = illustrated ? inforText : textOnly;
        body.text = page.description;
        displayImage.sprite = page.image;
        displayText.text = page.title;

        pageCountLabel.text = $"{_currentIndex + 1} / {_pages.Count}";
        for (int i = 0; i < pageBars.Length; i++)
        {
            var bar = pageBars[i];
            bar.gameObject.SetActive(_pages.Count <= pageBars.Length && i < _pages.Count);
            bar.color = i == _currentIndex ? new Color32(235, 167, 48, 255) : new Color32(64, 84, 113, 255);
        }

        // 按钮状态
        prevBtn.gameObject.SetActive(_currentIndex > 0);
        nextBtn.gameObject.SetActive(_currentIndex < _pages.Count - 1);
        completeBtn.gameObject.SetActive(_currentIndex == _pages.Count - 1);
    }

    public void NextPage()
    {
        if (_currentIndex < _pages.Count - 1)
        {
            _currentIndex++;
            UpdatePage();
            GM.Ins.AM.PlayAudio(AudioCueType.Click);
        }
    }

    public void PrevPage()
    {
        if (_currentIndex > 0)
        {
            _currentIndex--;
            UpdatePage();
            GM.Ins.AM.PlayAudio(AudioCueType.Click);
        }
    }

    /// <summary>显示一次关卡提示；不受永久已读标记影响，完成后回调调用方。</summary>
    public void ShowTransient(string title, string body, System.Action onComplete, Sprite illustration = null)
    {
        Show(new TutorialData { pages = new List<TutorialPage> { new TutorialPage { title = title, description = body, image = illustration } } }, null);
        transientCompletion = onComplete;
    }

    /// <summary>结束当前教学，临时提示只通知调用方。</summary>
    public void CompleteTutorial()
    {
        if (!gameObject.activeInHierarchy) return;
        var completion = transientCompletion;
        transientCompletion = null;
        if (completion == null) GM.Ins.PLAYERPROFILE.seenTutorials.Add(_currentLevelName);
        bool battleStart = _isBattleStart;
        _isBattleStart = false;
        if (battleStart) BattleScene.Ins.BM.CompleteBattleIntroduction();
        gameObject.SetActive(false);
        GM.Ins.AM.PlayAudio(AudioCueType.Close);
        completion?.Invoke();
    }

    private void OnDisable()
    {
        var completion = transientCompletion;
        transientCompletion = null;
        if (completion == null) return;
        // Esc关闭也算跳过本次说明；转场回调由调用方校验所属战斗，不能推进新场景。
        completion.Invoke();
    }
}
