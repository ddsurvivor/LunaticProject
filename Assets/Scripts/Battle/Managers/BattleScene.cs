
using UnityEngine;
using Sirenix.OdinInspector;

/// <summary>
/// 战斗场景中的唯一单例
/// 负责引用所有管理器
/// </summary>

    public class BattleScene: MonoSingleton<BattleScene>
    {
        public BattleManager BM;
        public UIManager UM;
        public ClickManager CM;
        public TimeManager TM;
        

        [SerializeField, LabelText("战斗 BGM"), Tooltip("填写 MUSIC 使用的音频地址，留空续播剧情音乐或保持静音。")]
        private string battleMusic;

        /// <summary>入场或战斗剧情结束时应用本场配乐。</summary>
        internal void ApplyBattleMusic()
        {
            if (GM.Ins != null && GM.Ins.AM != null) GM.Ins.AM.ApplySceneMusic(battleMusic);
        }

        public void Start()
        {
            ApplyBattleMusic();
            BM.Init();
            UM.Init();
        }
        
        
    }
