using System;
using System.Collections.Generic;
using System.Reflection;
using Sirenix.OdinInspector;
using Sirenix.Serialization;
using UnityEngine;

/// <summary>
/// 玩家存档文件
/// </summary>
[System.Serializable]
public partial class PLAYERPROFILE
{
    //public static PLAYERPROFILE instance;
    [OdinSerialize] public Dictionary<string, int> finishNodeDic = new Dictionary<string, int>();
    public HashSet<string> claimedChoiceExperience = new(); // 选项标识含剧本和行号，每名角色分别记录实际到账的经验。

    [OdinSerialize]
    /// <summary>
    /// 棋子角色数据
    /// </summary>
    public Player[] player = new Player[20];

    public MemeProgress memeProgress = new(); // 队伍永久解锁，不随单场战斗清除。
    public PowerSpineProgress powerSpineProgress = new(); // 动力脊设施进度，旧档缺字段时为零级。

    [Header("进度存档")] public int dateYear = 1567;
    public int dateMonth = 1;
    public int dateDay = 45;
    public Daytime daytime = Daytime.上午;
    public string currentMap = "TEST";
    public string currentScene = "Playing";
    public int curSmallMapIndex = 0;

    [Header("道具存档")] public List<ItemPack> itemPacks = new();
    public int coins; // 金币数量

    [Header("教程存档")] public List<string> seenTutorials = new List<string>();

    [Header("存档信息")] public DateTime lastSaveTime;
    public bool isNewGame = false;
    public int chapterNumber;
    public string chapterTitle;
    public string currentStoryId;

    // 实际读取的表格文件名，与用于显示的剧情标题分开保存。
    public string currentScriptFile;

    // 旧存档没有这些字段时，默认按已完成/地图状态加载，不猜测是否需要重播。
    public bool isStoryInProgress;
    public string resumeStoryScript;
    public string selectedChoiceId, choiceReturnCommand; // 读档从分支表开头重播时保留选项来源。

    public void BeginStory(string scriptFile)
    {
        isStoryInProgress = !string.IsNullOrWhiteSpace(scriptFile);
        resumeStoryScript = isStoryInProgress ? scriptFile : null;
        if (isStoryInProgress) isNewGame = false;
    }

    public void EndStory()
    {
        isStoryInProgress = false;
        resumeStoryScript = null;
        selectedChoiceId = choiceReturnCommand = null;
    }

    public bool TryGetStoryToResume(out string scriptFile)
    {
        scriptFile = isStoryInProgress ? resumeStoryScript : null;
        return !string.IsNullOrWhiteSpace(scriptFile);
    }

    public static int GetChapterNumberFromScript(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return 0;
        string name = System.IO.Path.GetFileName(fileName.Replace('\\', '/'));
        var match = System.Text.RegularExpressions.Regex.Match(name, @"^EXC([1-4])",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return match.Success ? match.Groups[1].Value[0] - '0' : 0;
    }

    private static string GetChapterName(int number)
    {
        switch (number)
        {
            case 1: return "第一章";
            case 2: return "第二章";
            case 3: return "第三章";
            case 4: return "第四章";
            default: return "";
        }
    }

    public void RecordScriptChapter(string fileName)
    {
        currentScriptFile = fileName;
        int number = GetChapterNumberFromScript(fileName);
        if (number == 0) return; // 非 EXC 支线保留已知章节。
        chapterNumber = number;
        chapterTitle = GetChapterName(number);
    }

    public string GetSaveChapterTitle()
    {
        int number = GetChapterNumberFromScript(currentScriptFile);
        // 兼容旧存档：剧情标识中确实存了 EXC 文件名时，也能推断章节。
        if (number == 0) number = GetChapterNumberFromScript(currentStoryId);
        if (number != 0) return GetChapterName(number);
        return string.IsNullOrWhiteSpace(chapterTitle) ? GetChapterName(chapterNumber) : chapterTitle;
    }


    // 插件仓库
    public List<int> componentInventory = new List<int>();
    // private void Awake()
    // {
    //     //instance = this;
    //     新游戏初始化数值();
    // }

    public void 新游戏初始化数值()
    {
        Debug.Log("检测为新游戏,初始化数值");
        sideQuestStates = new Dictionary<string, int>();
        claimedChoiceExperience = new HashSet<string>();
        coins = GameConst.initialCoins;
        powerSpineProgress = new PowerSpineProgress();

        player = new Player[20];
        player[0] = new Player();
        player[0].NAME = "邱悟";
        player[0].HP = 15; //体力
        player[0].HPMAX = 15;
        player[0].STAYING = 30; //耐力
        player[0].STAYINGMAX = 30;
        player[0].PHYSIQUE = 4; //体能
        player[0].TACTICS = 5; //作战
        player[0].YIZHI = 5;
        player[0].TALK = 5;
        player[0].RECOGNITION = 3; //模式识别
        player[0].spriteName = "PC01C1";
        player[0].Level = 1;
        

        player[1] = new Player();
        // player[2] ── 绿
        player[1].NAME = "绿";
        player[1].PHYSIQUE = 2; // 体能
        player[1].YIZHI = 4; // 意志
        player[1].TALK = 3; // 沟通 
        player[1].TACTICS = 4; // 作战
        player[1].RECOGNITION = 7; // 模式识别 
        player[1].HP = 10; // 当前生命
        player[1].HPMAX = 10; // 生命上限
        player[1].STAYING = 20; // 耐力
        player[1].STAYINGMAX = 20;
        player[1].spriteName = "PC02C1";
        player[1].Level = 1;
        

// player[2] ── 马赛
        player[2] = new Player();
        player[2].NAME = "马赛";
        player[2].PHYSIQUE = 4; // 体能 
        player[2].YIZHI = 3; // 意志 
        player[2].TALK = 5; // 沟通
        player[2].TACTICS = 6; // 作战 
        player[2].RECOGNITION = 2; // 模式识别
        player[2].HP = 30; // 当前生命
        player[2].HPMAX = 30; // 生命上限
        player[2].STAYING = 20;
        player[2].STAYINGMAX = 20;
        player[2].spriteName = "PC03C1";
        player[2].Level = 1;


        // 技能点测试
        player[0].SkillPoints = 5;
        player[1].SkillPoints = 5;
        player[2].SkillPoints = 5;

        //componentInventory.AddRange(new List<int>(){5,13,3});
        // 道具
        itemPacks.Clear();
        itemPacks.Add(new ItemPack(ItemName.能量包, 6));
        itemPacks.Add(new ItemPack(ItemName.医疗单元I型, 3));
        //itemPacks.Add(new ItemPack(ItemName.专速达, 3));
        //itemPacks.Add(new ItemPack(ItemName.巡飞雷, 3));
        //itemPacks.Add(new ItemPack(ItemName.便携手榴弹, 2));
        //itemPacks.Add(new ItemPack(ItemName.应急医疗单元, 2));
        //初始化
        isNewGame = true;
        EndStory();

        dateYear = 1567;
        dateMonth = 1;
        dateDay = 45;
    }


    public void 保存任务进度(string 任务, int 进度)
    {
        if (finishNodeDic.ContainsKey(任务))
        {
            finishNodeDic[任务] = 进度;
        }
        else
        {
            finishNodeDic.Add(任务, 进度);
        }

        if (isNewGame) isNewGame = false; // 只要保存过一次任务进度，就不再是新游戏了
    }

    public void Modify(int index, string fieldName, int value)
    {
        if (index < 0 || index >= player.Length)
        {
            Debug.LogError($"修改属性时index越界!");
            return;
        }

        PropertyInfo propertyInfo = typeof(Player).GetProperty(fieldName,
            BindingFlags.Public | BindingFlags.Instance);
        if (propertyInfo == null)
        {
            Debug.LogError($"修改属性失败：Player 中不存在属性 {fieldName}!");
            return;
        }

        if (propertyInfo.PropertyType != typeof(int))
        {
            Debug.LogError($"修改属性失败：{fieldName} 不是 int 类型");
            return;
        }

        Player p = player[index];
        int oldVal = (int)propertyInfo.GetValue(p);
        int newVal = oldVal + value;
        propertyInfo.SetValue(p, newVal);
        player[index] = p;
        Debug.Log($"修改属性测试: {index} 的 {fieldName} 从 {oldVal} 改为 {newVal}");
    }

    public T 获取数据<T>(string fieldName, int index)
    {
        Player[] players = player;

        if (index < 0 || index >= players.Length)
            throw new IndexOutOfRangeException(
                $"Index {index} is out of range for the players array.");

        Player selectedPlayer = players[index];
        PropertyInfo propertyInfo =
            typeof(Player).GetProperty(fieldName, BindingFlags.Public | BindingFlags.Instance);

        if (propertyInfo == null)
            throw new ArgumentException($"Property '{fieldName}' not found in Player.");

        if (propertyInfo.PropertyType != typeof(T))
            throw new InvalidOperationException(
                $"Property '{fieldName}' is not of type {typeof(T).Name}.");
        object baseValue = propertyInfo.GetValue(selectedPlayer);

        if (typeof(T) == typeof(int))
        {
            int intValue = (int)baseValue;

            #region 主角技能

            if (index == 0)
            {
                bool isTargetField =
                    fieldName == nameof(Player.YIZHI) ||
                    fieldName == nameof(Player.PHYSIQUE) ||
                    fieldName == nameof(Player.TALK);
                int skillLevel = 0;
                剧本技能.当前技能.TryGetValue("继承者", out skillLevel);
                if (isTargetField && skillLevel > 0)
                {
                    intValue += 3;
                }
            }

            #endregion

            return (T)(object)intValue;
        }

        // 对非 int 直接返回
        return (T)baseValue;
    }

    public int 获取任务进度(string t)
    {
        int rt = 0;
        if (finishNodeDic.ContainsKey(t))
        {
            rt = finishNodeDic[t];
        }
        // try
        // {
        // }
        // catch (IndexOutOfRangeException e)
        // {
        //     Debug.LogError("此任务没有做过或者任务名输入错误"+e);
        // }
        // catch (KeyNotFoundException e)
        // {
        //     Debug.LogError("此任务没有做过或者任务名输入错误"+e);
        // }

        return rt;
    }

    public Player GetPlayer(int index)
    {
        if (index >= 100 && index < 1000)
        {
            index = index -= 100;
        }

        if (index < 0 || index >= player.Length)
        {
            Debug.LogWarning($"修改属性时index越界!index = {index}");
            return null;
        }

        return player[index];
    }

    public void SetPlayer(int index, int curHealth, int curAmmo, int curMana)
    {
        if (index < 0 || index >= player.Length)
        {
            Debug.LogError($"修改属性时index越界!index = {index}");
            return;
        }

        player[index].curHealth = curHealth;
        player[index].curAmmo = curAmmo;
        player[index].curMana = curMana;
    }

    /// <summary>循环选项对同一角色只发放一次经验，返回是否需要展示本次奖励。</summary>
    internal bool TryGrantChoiceExperience(string choiceId, int index, int amount)
    {
        if (player == null || index < 0 || index >= player.Length || player[index] == null || amount <= 0) return false;
        claimedChoiceExperience ??= new HashSet<string>();
        string key = $"{choiceId}:{index}";
        if (claimedChoiceExperience.Contains(key)) return false;
        var recipient = player[index];
        int level = recipient.Level, exp = recipient.Exp;
        ModPlayer(index, 22, (int)AttrOp.Add, amount);
        // 升级可能清空经验，等级和经验均未变化时不消耗领取资格。
        if (recipient.Level == level && recipient.Exp == exp) return false;
        return claimedChoiceExperience.Add(key);
    }

    public void ModPlayer(int index, int attr, int mod, int val = 0)
    {
        if (player.Length <= index || index < 0)
        {
            Debug.LogError($"修改属性时index越界!index = {index}");
            return;
        }

        player[index].AccessAttribute(attr, (AttrOp)mod, val);
    }

    #region 仓库存档

    public int GetItemNum(ItemName itemName)
    {
        var item = GM.Ins.PLAYERPROFILE.itemPacks
            .Find(t => t.itemName == itemName);
        return item != null ? item.itemNum : 0;
    }

    public void CostItem(ItemName itemName, int num)
    {
        var item = GM.Ins.PLAYERPROFILE.itemPacks
            .Find(t => t.itemName == itemName);
        if (item != null)
        {
            item.itemNum -= num;
            if (item.itemNum <= 0)// 数量不足时全部扣除，并从列表中移除
            {
                item.itemNum = 0;
                itemPacks.Remove(item);
            }
        }
    }

    public void AddItem(ItemName itemName, int num)
    {
        Debug.Log($"添加道具: {itemName} 数量: {num}");
        var item = GM.Ins.PLAYERPROFILE.itemPacks
            .Find(t => t.itemName == itemName);
        if (item != null)
        {
            item.itemNum += num;
        }
        else
        {
            GM.Ins.PLAYERPROFILE.itemPacks
                .Add(new ItemPack(itemName, num));
        }
    }

    public bool HasEnoughMoney(int cost)
    {
        return coins >= cost;
    }

    public void CostMoney(int cost)
    {
        coins -= cost;
        if (coins < 0) coins = 0;
    }
    
    public void AddComponentToInventory(int componentId)
    {
        ComponentData compData = GM.Ins.DM.componentConfig.GetData(componentId);
        if (compData == null) return;
        if (!componentInventory.Contains(componentId))
        {
            componentInventory.Add(componentId);
            Debug.Log($"添加组件 {componentId} 到仓库");
            if (BattleScene.Ins != null) BattleScene.Ins.UM.ShowItemGet(compData);
        }
        else
        {
            // 显示提示
            Debug.LogWarning($"组件 {componentId} 已经在仓库中");
        }
    }

    #endregion
}
