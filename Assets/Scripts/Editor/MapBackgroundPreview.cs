using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>只在编辑器动画模式采样启用状态，退出时由 Unity 还原原值。</summary>
internal sealed class MapBackgroundPreview : IDisposable
{
    private AnimationModeDriver driver;
    internal bool Active => driver && AnimationMode.InAnimationMode(driver);

    internal void Show(Dictionary<GameObject, bool> states)
    {
        Dispose();
        if (AnimationMode.InAnimationMode() || EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("请先退出播放或其他动画预览。");

        driver = ScriptableObject.CreateInstance<AnimationModeDriver>();
        driver.hideFlags = HideFlags.HideAndDontSave;
        EditorSceneManager.sceneSaving += BeforeSave;
        EditorApplication.playModeStateChanged += BeforePlay;
        AssemblyReloadEvents.beforeAssemblyReload += Dispose;
        var on = Clip(1);
        var off = Clip(0);
        try
        {
            AnimationMode.StartAnimationMode(driver);
            if (!Active) throw new InvalidOperationException("无法进入动画预览。");
            // 分别以对象自身为根采样，避免路径中同名对象匹配错误。
            AnimationMode.BeginSampling();
            try
            {
                foreach (var pair in states)
                    if (pair.Key.activeSelf != pair.Value)
                        AnimationMode.SampleAnimationClip(pair.Key, pair.Value ? on : off, 0);
            }
            finally { AnimationMode.EndSampling(); }
            foreach (var pair in states)
                if (pair.Key.activeSelf != pair.Value)
                    throw new InvalidOperationException("无法预览 " + pair.Key.name);
            SceneView.RepaintAll();
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(on);
            UnityEngine.Object.DestroyImmediate(off);
        }
    }

    private static AnimationClip Clip(float value)
    {
        var clip = new AnimationClip { hideFlags = HideFlags.HideAndDontSave };
        AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.DiscreteCurve("", typeof(GameObject), "m_IsActive"),
            AnimationCurve.Constant(0, 1, value));
        return clip;
    }

    private void BeforeSave(Scene scene, string path) => Dispose();
    private void BeforePlay(PlayModeStateChange state) => Dispose();

    /// <summary>结束本 Inspector 拥有的预览，不停止其他工具的动画。</summary>
    public void Dispose()
    {
        EditorSceneManager.sceneSaving -= BeforeSave;
        EditorApplication.playModeStateChanged -= BeforePlay;
        AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
        if (Active) AnimationMode.StopAnimationMode(driver);
        if (driver) UnityEngine.Object.DestroyImmediate(driver);
        driver = null;
        SceneView.RepaintAll();
    }
}
