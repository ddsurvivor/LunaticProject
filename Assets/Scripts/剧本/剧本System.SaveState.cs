public partial class 剧本System
{
    private bool readingMapStory;
    private string readingMapScript;

    private void RecordReadingStory(string scriptFile)
    {
        // 战斗日志等也使用剧本System，只记录大地图的剧情阅读器。
        if (大地图System.instance == null || 大地图System.instance.剧情 != this ||
            已储存剧本 == null || 已储存剧本.Length == 0) return;
        readingMapStory = true;
        readingMapScript = scriptFile;
        GM.Ins.PLAYERPROFILE.BeginStory(scriptFile);
    }

    public void CaptureReadingState(PLAYERPROFILE profile)
    {
        // 关闭设置、隐藏阅读器或读档转场时不等于剧情完成。
        if (readingMapStory) profile.BeginStory(readingMapScript);
    }

    /// <summary>结束剧情阅读记录，并立即停止音乐、音效及待加载的播放请求。</summary>
    public void EndReadingStory() => EndReadingStory(false);

    /// <summary>阅读器正常结束后回到所属地图或战斗，其他宿主仍按普通关闭清理。</summary>
    internal void ReturnToScene()
    {
        if (readerAudioStopped) return;
        var map = 大地图System.instance;
        var battle = BattleScene.Ins;
        bool onMap = map != null && map.剧情 == this;
        bool inBattle = battle != null && battle.gameObject.scene == gameObject.scene;
        EndReadingStory(onMap || inBattle);
        if (onMap) map.ApplyMapMusic();
        else if (inBattle) battle.ApplyBattleMusic();
        if (onMap) HideReader(map.HideStoryBackdrop);
        else HideReader();
    }

    /// <summary>结束阅读记录，按目标场景决定是否交接在播音乐。</summary>
    internal void EndReadingStory(bool keepMusic)
    {
        StopReaderAudio(keepMusic);
        readingMapStory = false;
        readingMapScript = null;
        if (大地图System.instance != null && 大地图System.instance.剧情 == this)
            GM.Ins.PLAYERPROFILE.EndStory();
    }
}
