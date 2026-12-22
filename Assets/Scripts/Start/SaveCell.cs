using UnityEngine;
using UnityEngine.UI;

public class SaveCell : UIPanel
{
    public Text timeText;
    public Text chapterText;
    public int index;
    public Text slotText;
    public GameObject loadButton;

    [SerializeField] private GameObject saveButton;

    /// <summary>绑定预置的槽位内容，空槽不显示载入按钮。</summary>
    public void SetData(PLAYERPROFILE profile, bool loadOnly = false)
    {
        bool occupied = profile != null;
        slotText.text = (index + 1).ToString("D2");
        slotText.color = occupied ? new Color(0.66f, 0.64f, 0.58f) : new Color(0.32f, 0.32f, 0.30f);
        loadButton.SetActive(occupied);
        saveButton.SetActive(!loadOnly);
        timeText.text = occupied ? profile.lastSaveTime.ToString("yyyy-MM-dd   HH:mm:ss") : "";
        chapterText.color = occupied ? new Color(0.94f, 0.91f, 0.82f) : new Color(0.53f, 0.53f, 0.49f);
        chapterText.text = occupied ? profile.GetSaveChapterTitle() : "空存档位";
        if (occupied && !string.IsNullOrWhiteSpace(profile.currentStoryId))
            chapterText.text += "　" + profile.currentStoryId;
    }

    /// <summary>读取本槽存档，在确认场景可进入后切换进度。</summary>
    public void OnClickLoad()
    {
        // if (GM.Ins.DM.playerprofiles.ContainsKey(index))
        // {
        //     // 加载当前存档到玩家数据
        //     GM.Ins.PLAYERPROFILE = GM.Ins.DM.playerprofiles[index];
        //     GM.Ins.LoadPlayingScene();
        // }
        PLAYERPROFILE playerprofile = GM.Ins.DM.LoadData(index);
        if (playerprofile == null)
        {
            Debug.Log("存档不存在");
            return;
        }

        if (!GM.Ins.CanLoadScene(string.IsNullOrWhiteSpace(playerprofile.currentScene) ? "Playing" : playerprofile.currentScene)) return;
        GM.Ins.PLAYERPROFILE = playerprofile;
        GM.Ins.LoadPlayingScene(playerprofile.currentScene);
    }

    /// <summary>写入本槽并刷新，保存被游戏状态拦截时保留原显示。</summary>
    public void OnClickSave()
    {
        if (!saveButton.activeSelf) return;
        GM.Ins.DM.SaveData(index);
        if (GM.Ins.DM.playerprofiles.TryGetValue(index, out var saved))
            SetData(saved);
    }
}
