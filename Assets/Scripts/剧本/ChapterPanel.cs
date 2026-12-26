using System.Collections;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;

public class ChapterPanel : MonoBehaviour
{
    public Text chapterText;

    public float startDelay = 1.0f;

    private Sequence fadeTweener;

    [SerializeField]private CanvasGroup _canvasGroup;
    [SerializeField]
    private GameObject checkContinuePanel;// 继续或保存面板
    
    [Header("Video Settings")]
    [SerializeField] private VideoPlayer videoPlayer;      // 播放视频的 VideoPlayer 组件
    [SerializeField] private GameObject videoRawImageUI;  // 用于渲染视频的 UI 界面 (例如 RawImage)
    [SerializeField] private VideoClip singleChapterVideo;// 针对 ShowChapter 的转场视频
    [SerializeField] private VideoClip multiChapterVideo; // 针对 ShowChapters 的转场视频
    
    // 开启面板，淡入淡出显示文本章节标题
    public void ShowChapter(string chapterName, float fadeDuration = 1f, float displayDuration = 2f)
    {
        fadeTweener?.Kill(); // 如果之前有正在进行的淡入淡出动画，先停止它
        gameObject.SetActive(true);
        checkContinuePanel.SetActive(false); // 隐藏继续或保存面板
        StopAllCoroutines();
        StartCoroutine(PlayVideoAndExecute(singleChapterVideo, () =>
        {
            ExecuteShowChapter(chapterName, fadeDuration, displayDuration);
        }));
    }

    public void ShowChapters(string[] strings, float fadeDuration = 1f, float displayDuration = 2f)
    {
        fadeTweener?.Kill(); // 如果之前有正在进行的淡入淡出动画，先停止它
        gameObject.SetActive(true);
        checkContinuePanel.SetActive(false); // 隐藏继续或保存面板
        StopAllCoroutines();
        StartCoroutine(PlayVideoAndExecute(multiChapterVideo, () =>
        {
            ExecuteShowChapters(strings, fadeDuration, displayDuration);
        }));
    }
    private bool videoFailed;

    private void OnVideoError(VideoPlayer source, string message)
    {
        videoFailed = true;
        Debug.LogWarning($"章节视频播放失败，跳过视频：{message}", this);
    }

    private void StopVideo()
    {
        if (videoPlayer != null)
        {
            videoPlayer.errorReceived -= OnVideoError;
            videoPlayer.Stop();
        }
        if (videoRawImageUI != null) videoRawImageUI.SetActive(false);
    }

    private void OnDisable()
    {
        StopAllCoroutines();
        StopVideo();
        fadeTweener?.Kill();
    }

    private IEnumerator PlayVideoAndExecute(VideoClip clip, System.Action onVideoEnd)
    {
        StopVideo();
        chapterText.text = string.Empty;
        if (videoPlayer != null && videoPlayer.isActiveAndEnabled && clip != null && videoRawImageUI != null)
        {
            videoFailed = false;
            videoPlayer.errorReceived += OnVideoError;
            videoPlayer.clip = clip;
            videoPlayer.Prepare();

            // 解码器可能既不报错也不完成准备，等待期间不显示未写入的渲染纹理。
            float deadline = Time.realtimeSinceStartup + 5f;
            while (!videoFailed && !videoPlayer.isPrepared && Time.realtimeSinceStartup < deadline)
                yield return null;

            if (!videoFailed && videoPlayer.isPrepared)
            {
                videoPlayer.Play();
                deadline = Time.realtimeSinceStartup + (float)clip.length + 5f;
                while (!videoFailed && Time.realtimeSinceStartup < deadline)
                {
                    if (videoPlayer.frame >= 0)
                    {
                        if (!videoPlayer.isPlaying) break;
                        if (!videoRawImageUI.activeSelf) videoRawImageUI.SetActive(true);
                    }
                    yield return null;
                }
            }
            if (!videoFailed && Time.realtimeSinceStartup >= deadline)
                Debug.LogWarning($"章节视频超时，跳过视频：{clip.name}", this);
            StopVideo();
        }
        onVideoEnd?.Invoke();
    }

    // 开启面板，淡入淡出显示文本章节标题
    public void ExecuteShowChapter(string chapterName, float fadeDuration = 1f, float displayDuration = 2f)
    {
        
        // 使用DOTween fade实现
        chapterText.color =
            new Color(chapterText.color.r, chapterText.color.g, chapterText.color.b, 0f); // 初始透明
        chapterText.text = chapterName;
        fadeTweener = DOTween.Sequence().SetUpdate(true);
        fadeTweener.AppendInterval(startDelay);
        fadeTweener.Append(chapterText.DOFade(1f, fadeDuration).SetEase(Ease.Linear));
        fadeTweener.AppendInterval(displayDuration);
        fadeTweener.Append(chapterText.DOFade(0f, fadeDuration));
        fadeTweener.AppendCallback(() => checkContinuePanel.SetActive(true));
        //fadeTweener.AppendCallback(() => gameObject.SetActive(false));
    }

    public void ExecuteShowChapters(string[] strings, float fadeDuration = 1f, float displayDuration = 2f)
    {
        
        chapterText.color =
            new Color(chapterText.color.r, chapterText.color.g, chapterText.color.b, 0f); // 初始透明
        fadeTweener = DOTween.Sequence().SetUpdate(true);
        fadeTweener.AppendInterval(startDelay);
        foreach (var str in strings)
        {
            fadeTweener.AppendCallback(() => chapterText.text = str);
            fadeTweener.Append(chapterText.DOFade(1f, fadeDuration).SetEase(Ease.Linear));
            fadeTweener.AppendInterval(displayDuration);
            fadeTweener.Append(chapterText.DOFade(0f, fadeDuration));
        }

        fadeTweener.AppendCallback(() => checkContinuePanel.SetActive(true));
    }
    
    public void OnClickContinue()
    {
        // 淡出隐藏整体面板
        _canvasGroup.DOFade(0f, 0.5f).SetUpdate(true).OnComplete(() =>
        {
            this.gameObject.SetActive(false);
            checkContinuePanel.SetActive(false);
            _canvasGroup.alpha = 1f; // 重置alpha值，以便下次显示时正常显示
            GM.Ins.AM.停止音效("chapter-change");
            GM.Ins.AM.停止音效("day-change");
        });
    }
}
