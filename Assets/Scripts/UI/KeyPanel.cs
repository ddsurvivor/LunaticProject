using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class KeyPanel : MonoBehaviour
{
    public KeyCode keyCode;
    [SerializeField] private KeyCode characterKey; // 仅大地图配置角色快捷键。

    public GameObject panel;

    public UIPanel uiPanel;
    // Start is called before the first frame update
    void Start()
    {
        
    }

    // Update is called once per frame
    void Update()
    {
        // 保留已打开窗口的加点草稿，避免重复打开或跨转场抢占输入。
        if (characterKey != KeyCode.None && Input.GetKeyDown(characterKey) && uiPanel != null &&
            !uiPanel.gameObject.activeInHierarchy && 大地图System.是可以点击地图事件 && !GM.Ins.IsTransitioning &&
            uiPanel.TryGetComponent<UITabController>(out var tabs))
        {
            tabs.OpenCharacterAttributes();
            return;
        }
        if (Input.GetKeyDown(keyCode))
        {
            if(panel!=null) panel.SetActive(true);
            if(uiPanel!= null && !uiPanel.gameObject.activeInHierarchy) uiPanel.Open();
        }
    }
    
}
