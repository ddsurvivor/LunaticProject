using System;
using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.Serialization;

public class 大地图System : SerializedMonoBehaviour
{
    public static 大地图System instance;
    public 剧本System 剧情;
    public GameObject[] 地图;
    public GameObject 当前地图;
    [SerializeField, LabelText("大地图 BGM"), Tooltip("填写 MUSIC 使用的音频地址，留空续播剧情音乐或保持静音。")]
    private string mapMusic;

    /// <summary>仅在地图实际接管时应用，避免剧情内切换底图时抢播。</summary>
    internal void ApplyMapMusic() => GM.Ins.AM?.ApplySceneMusic(mapMusic);

    [Tooltip("新游戏的初始地图名称；留空使用场景配置的当前地图")]
    [SerializeField] private string initialMapName = "";
    private bool mapInitialized;
    private bool storyStartupHandled;
    private DaytimeSystem defaultDaytimeSystem;
    public CanvasGroup gameoverPanel;
    public GameObject mapRoot;
    [Tooltip("AVG 入场时遮挡地图，首句剧情显示后关闭。")]
    [SerializeField] private GameObject startupMapCover;

    [LabelText("调试模式显示所有关卡")]
    public bool isDebugMode;

    [LabelText("第一章剧情节点ID")]
    [SerializeField]
    private string firstNode = "PR0";

    public static bool 是可以点击地图事件;
    /// <summary>地图作为剧情背景时仍需适配窗口，不能据此放行玩家输入。</summary>
    internal static bool CanFitMapBounds => 是可以点击地图事件 || (instance != null && instance.mapBehindStory);

    #region 进入剧情视觉反馈

    public float 点击后放大倍率;
    public float 点击后放大进行时间;
    public float 点击进入剧情编辑器等待时间 = 0.8f;

    #endregion

    public 任务节点[] NodeList; //任务节点列表
    [SerializeField]
    private DaytimeSystem daytimeSystem;

    // 二级地图
    public Dictionary<int, GameObject> SmallMapDict = new Dictionary<int, GameObject>();


    [Header("UI面板")]
    public InventoryPanel inventoryPanel;

    public ChapterPanel chapterPanel;
    
    public TutorialUI tutorial;
    public ItemGetPanel itemGetPanel;
    public MessagePanel messagePanel;
    public BattleStartUIPanel battleStartUIPanel;
    public NotificationManager notificationManager;
    public EndingCreditsPlayer endingCreditsPlayer;

    public GameObject blackFront;//黑幕
    private bool storyBackdropRequested; // 入场黑底可在剧情明确以地图为背景时暂时让开。
    private bool mapBehindStory;
    private GameObject storyCGCover;
    private string retryStory; // 失败前最后一次选择所在的剧本。
    private SavePanel failureLoadPanel; // 只在失败页读取存档时创建。

    /// <summary>关闭剧情及其音频后显示失败页面，不在后台重播失败分支。</summary>
    public void 失败()
    {
        // 结束阅读会清空选项记录，先保留选项来源，避免重试时再次进入死亡段。
        string choice = GM.Ins.PLAYERPROFILE.selectedChoiceId;
        int separator = choice?.LastIndexOf('_') ?? -1;
        retryStory = separator > 0 ? choice.Substring(0, separator) : null;

        剧情.EndReadingStory();
        剧情.HideReader();
        gameoverPanel.gameObject.SetActive(true);
        gameoverPanel.alpha = 0f;
        gameoverPanel.DOFade(1f, 1f);
    }

    /// <summary>从失败前的选择段重新开始，没有可返回的选项时回到标题。</summary>
    public void RetryFailedStory()
    {
        if (!gameoverPanel.gameObject.activeSelf || GM.Ins.IsTransitioning) return;
        if (string.IsNullOrEmpty(retryStory))
        {
            OnClickQuit();
            return;
        }

        if (failureLoadPanel != null) Destroy(failureLoadPanel.gameObject);
        gameoverPanel.DOKill();
        gameoverPanel.gameObject.SetActive(false);
        剧情.ShowReader();
        剧情.设置新剧本(retryStory);
        剧情.Next();
    }

    /// <summary>从失败页打开只读的存档列表，防止将死亡状态覆盖到原存档。</summary>
    public void OpenFailureLoad(SavePanel prefab)
    {
        if (!gameoverPanel.gameObject.activeSelf || GM.Ins.IsTransitioning) return;
        if (failureLoadPanel == null) failureLoadPanel = Instantiate(prefab, gameoverPanel.transform);
        failureLoadPanel.ShowPanel();
        foreach (var cell in failureLoadPanel.saveCells)
        {
            GM.Ins.DM.playerprofiles.TryGetValue(cell.index, out var profile);
            cell.SetData(profile, true);
        }
    }

    private void OnEnable()
    {
        
    }

    public void StartFirstNode()
    {
        if (GM.Ins.PLAYERPROFILE.isNewGame)
        {
            Debug.Log("检测到新游戏,开始第一章剧情");
            ShowStoryBackdrop();
            开始剧情(firstNode);
            GM.Ins.PLAYERPROFILE.isNewGame = false;
        }
    }
    

    public void 开始剧情(string t)
    {
        if (!是可以点击地图事件)
        {
            return;
        }

        是可以点击地图事件 = false;

        当前地图.transform.DOScale(Vector3.one * 点击后放大倍率, 点击后放大进行时间).OnComplete(() =>
        {
            当前地图.transform.localScale = Vector3.one;
        });
        StartCoroutine(wait());

        IEnumerator wait()
        {
            yield return new WaitForSeconds(点击进入剧情编辑器等待时间);
            是可以点击地图事件 = true;
            剧情.ShowReader();
            剧情.设置新剧本(t);
            剧情.Next();
            HideStartupMapCover();
        }
    }

    private void Awake()
    {
        是可以点击地图事件 = true;
        instance = this;
        defaultDaytimeSystem = daytimeSystem;
        // Playing 在 GM 淡出转场之前先遮住地图，AVG 仍使用专用入场遮罩。
        if (startupMapCover != null) startupMapCover.SetActive(true);
        else ShowStoryBackdrop();
    }

    private void Start()
    {
        InitializeMap();
        // 读档切场景时由 GM 在转场完全结束后调用，避免 Start 抢先播放。
        if (GM.Ins != null && !GM.Ins.IsTransitioning)
            StartStoryAfterLoad();
    }

    public void StartStoryAfterLoad(string storyAfterBattle = "")
    {
        if (!mapInitialized || storyStartupHandled) return;
        storyStartupHandled = true;
        if (!string.IsNullOrWhiteSpace(storyAfterBattle))
        {
            BlackSceneChapter(storyAfterBattle);
            return;
        }

        var profile = GM.Ins.PLAYERPROFILE;
        if (profile.TryGetStoryToResume(out string scriptFile))
        {
            Debug.Log($"恢复未完成剧情，从头播放：{scriptFile}");
            开始剧情(scriptFile);
        }
        else if (!isDebugMode && profile.isNewGame)
        {
            StartFirstNode();
        }
        else
        {
            ApplyMapMusic();
            HideStartupMapCover();
            HideStoryBackdrop();
        }
    }

    /// <summary>仅地图阅读器的 CGACTIVE(0) 可显示地图，阅读期间仍拦截地图输入。</summary>
    internal void ShowMapBehindStory()
    {
        是可以点击地图事件 = false;
        mapBehindStory = true;
        // 只收起 CG 专用底图，保留阅读器的透明「遮挡BG」拦截射线。
        if (storyCGCover == null)
            storyCGCover = 剧情.BG.transform.parent.Find("CG遮挡BG")?.gameObject;
        if (storyCGCover != null) storyCGCover.SetActive(false);
        // 直接读档进入首行时，半屏 CG 的黑底可能还没被普通 CG 收起。
        var halfRoot = 剧情.HALFCG != null ? 剧情.HALFCG.transform.parent : null;
        if (halfRoot != null && halfRoot.name == "cgRoot") halfRoot.gameObject.SetActive(false);
    }

    private void RestoreStoryCGCover()
    {
        mapBehindStory = false;
        if (storyCGCover != null) storyCGCover.SetActive(true);
    }

    /// <summary>入场或即将淡出阅读器切场时，先遮住下方地图。</summary>
    internal void ShowStoryBackdrop()
    {
        storyBackdropRequested = true;
        RestoreStoryCGCover();
        if (blackFront != null) blackFront.SetActive(true);
    }

    /// <summary>无后续剧情或阅读器完全关闭时，才将操作权交还地图。</summary>
    internal void HideStoryBackdrop()
    {
        RestoreStoryCGCover();
        storyBackdropRequested = false;
        是可以点击地图事件 = true;
    }

    private void LateUpdate()
    {
        // CG、FULLCG 和 CGACTIVE(1) 都会重新启用 BG，NEXT 换表则沿用原来的背景。
        if (mapBehindStory && (剧情.BG.gameObject.activeSelf || !剧情.gameObject.activeSelf))
            RestoreStoryCGCover();

        // 战斗入场会立即关闭阅读器，读档也可直接发起转场。渲染前以转场状态为准。
        var gm = GM.Ins;
        bool covered = (gm != null && gm.IsTransitioning) || (storyBackdropRequested && !mapBehindStory);
        if (blackFront != null && blackFront.activeSelf != covered) blackFront.SetActive(covered);
    }

    /// <summary>剧情准备好后移除入场遮罩；无需播放剧情时直接显示地图。</summary>
    public void HideStartupMapCover()
    {
        if (startupMapCover != null) startupMapCover.SetActive(false);
    }

    /// <summary>等待 GM 数据准备完毕后恢复地图；场景加载回调和 Start 均可安全调用。</summary>
    public void InitializeMap()
    {
        if (mapInitialized || GM.Ins == null || GM.Ins.PLAYERPROFILE == null) return;
        if (地图 == null || 地图.Length == 0)
        {
            Debug.LogError("大地图未配置可用地图。", this);
            return;
        }
        var profile = GM.Ins.PLAYERPROFILE;
        GameObject target = profile.isNewGame ? null : FindMap(profile.currentMap);
        if (target == null)
        {
            if (!profile.isNewGame)
                Debug.LogWarning($"存档地图“{profile.currentMap}”不存在，使用场景初始地图。", this);
            target = FindMap(initialMapName);
            if (target == null && 当前地图 != null && Array.IndexOf(地图, 当前地图) >= 0)
                target = 当前地图;
            if (target == null)
                target = Array.Find(地图, map => map != null && map.activeSelf);
            if (target == null)
                target = Array.Find(地图, map => map != null);
            profile.curSmallMapIndex = 0;
        }
        if (target == null)
        {
            Debug.LogError("大地图未配置可用地图。", this);
            return;
        }

        打开地图(target.name);
        mapInitialized = true;
    }

    private GameObject FindMap(string mapName)
    {
        return 地图 == null ? null : Array.Find(地图, map => map != null && map.name == mapName);
    }

    /// <summary>写入存档前同步实际选中的地图；战斗场景没有大地图时保留已有记录。</summary>
    public void CaptureMapState()
    {
        if (mapInitialized && 当前地图 != null)
            GM.Ins.PLAYERPROFILE.currentMap = 当前地图.name;
        if (剧情 != null) 剧情.CaptureReadingState(GM.Ins.PLAYERPROFILE);
    }

    /// <summary>记录剧情完成，淡出阅读器并刷新任务节点。</summary>
    public void 剧情结束()
    {
        剧情.ReturnToScene();
        //当前地图.transform.DOScale(Vector3.one, 点击后放大进行时间);
        foreach (var node in NodeList)
        {
            node.UpdateState();
        }
    }

    public void 打开地图(string t)
    {
        GameObject target = FindMap(t);
        if (target == null)
        {
            Debug.LogWarning($"找不到地图“{t}”，保留当前地图。", this);
            return;
        }

        var profile = GM.Ins.PLAYERPROFILE;
        if (profile.currentMap != t)
            profile.curSmallMapIndex = 0;
        当前地图 = target;
        profile.currentMap = t;
        当前地图.transform.localScale = Vector3.one;
        foreach (var map in 地图)
        {
            if (map != null) map.SetActive(map == target);
        }

        // 先关闭上次残留的二级地图，再恢复存档中选中的一张。
        foreach (var pair in SmallMapDict ?? new Dictionary<int, GameObject>())
        {
            if (pair.Value != null)
                pair.Value.SetActive(pair.Key == profile.curSmallMapIndex && pair.Key != 0);
        }

        // 地图切换后重新取时间系统，避免沿用上一张地图的组件。
        daytimeSystem = 当前地图.GetComponent<DaytimeSystem>() ?? defaultDaytimeSystem;
        daytimeSystem?.UpdateDaytimeImage();
        if (!isDebugMode)
            UpdateMission();
        else
            NodeList = mapRoot.GetComponentsInChildren<任务节点>(true);
    }

    private void UpdateMission()
    {
        NodeList = mapRoot.GetComponentsInChildren<任务节点>(true);
        foreach (var node in NodeList)
        {
            node.UpdateState();
        }
    }

    public void RefreshAllNodes()
    {
        foreach (var node in NodeList)
        {
            node.UpdateState();
        }
    }

    /// <summary>
    /// 点击进入二级地图
    /// </summary>
    /// <param name="mapID"></param>
    public void SmallMapActive(int mapID, bool active)
    {
        if (SmallMapDict.ContainsKey(mapID))
        {
            SmallMapDict[mapID].SetActive(active);
            var profile = GM.Ins.PLAYERPROFILE;
            if (active)
                profile.curSmallMapIndex = mapID;
            else if (profile.curSmallMapIndex == mapID)
                profile.curSmallMapIndex = 0;
        }
    }


    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    public void OnClickQuit()
    {
        // 加载开始场景
        GM.Ins.LoadScene("StartScene");
    }

    public void BlackSceneChapter(string endLog)
    {
        if (endLog != "")
        {
            ShowStoryBackdrop();
            开始剧情(endLog);
        }
    }
    
    public DaytimeSystem GetDaytimeSystem()
    {
        if (daytimeSystem == null)
            daytimeSystem = 当前地图.GetComponent<DaytimeSystem>() ?? defaultDaytimeSystem;
        return daytimeSystem;
    }
}
