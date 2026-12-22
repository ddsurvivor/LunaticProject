using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>只回看阅读器本次展示的内容，不执行剧本指令。</summary>
public sealed class StoryHistoryPanel : MonoBehaviour
{
    public readonly struct Entry
    {
        public readonly string Story, Speaker, Text;
        public readonly bool Choice;

        public Entry(string story, string speaker, string text, bool choice)
        {
            Story = story;
            Speaker = speaker;
            Text = text;
            Choice = choice;
        }
    }

    [SerializeField] private StoryHistoryRow rowPrefab;
    [SerializeField] private ScrollRect scroll;
    [SerializeField] private RectTransform window;
    [SerializeField] private Text chapter, location;
    [SerializeField] private GameObject empty;
    [SerializeField] private Button back;
    private readonly List<StoryHistoryRow> rows = new List<StoryHistoryRow>();

    private void Awake() => back.onClick.AddListener(Close);

    private void OnRectTransformDimensionsChange()
    {
        if (window == null) return;
        var size = ((RectTransform)transform).rect.size;
        window.localScale = Vector3.one * Mathf.Min(1f, Mathf.Min(size.x / 1520f, size.y / 900f));
    }

    /// <summary>按原显示顺序分组，打开时定位到最新一句。</summary>
    public void Show(IReadOnlyList<Entry> entries, string story)
    {
        gameObject.SetActive(true);
        transform.SetAsLastSibling();
        var profile = GM.Ins?.PLAYERPROFILE;
        string title = profile?.GetSaveChapterTitle();
        chapter.text = string.IsNullOrWhiteSpace(title) ? "当前剧情" : title;
        location.text = profile == null ? story :
            $"{story}    {profile.dateYear}/Q{profile.dateMonth}/{profile.dateDay}    {profile.daytime}";
        empty.SetActive(entries.Count == 0);
        float offset = 0;
        int index = 0;
        string previous = null;
        foreach (var entry in entries)
        {
            if (previous != entry.Story && !string.IsNullOrEmpty(entry.Story))
                offset = Row(index++).Bind(entry, offset, true);
            previous = entry.Story;
            offset = Row(index++).Bind(entry, offset, false);
        }
        for (int i = index; i < rows.Count; i++) rows[i].gameObject.SetActive(false);
        scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, offset);
        scroll.StopMovement();
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition = 0;
    }

    private StoryHistoryRow Row(int index)
    {
        if (index == rows.Count) rows.Add(Instantiate(rowPrefab, scroll.content, false));
        return rows[index];
    }

    /// <summary>仅关闭回看层，保留对话游标和待选分支。</summary>
    public void Close() => gameObject.SetActive(false);
}
