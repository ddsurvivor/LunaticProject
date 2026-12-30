using System.Collections.Generic;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
#if UNITY_EDITOR
using UnityEditor;
using System.IO;
#endif

[DefaultExecutionOrder(-100)]
public class AudioManager : SerializedMonoBehaviour
{
    public float BGM音量 => GM.Ins.DM.settingsData.bgmVolume;
    public float SE音量  => GM.Ins.DM.settingsData.sfxVolume;

    [Title("核心配置")]
    public AudioConfig audioConfig;
    public AudioMixer audioMixer;
#if UNITY_EDITOR
    [SerializeField, LabelText("编辑器使用 Addressables")]
    [Tooltip("开启后使用与发布版相同的加载流程，用于检查音频资源包。")]
    private bool useAddressablesInEditor;
#endif

    [Title("运行时状态 (只读观察)")]
    [ShowInInspector, ReadOnly]
    private AudioSource bgmAudioSource;
    private GameObject seAudioSourcePool;

    // 两种加载方式共用音频缓存，供播放和停止接口使用。
    private Dictionary<string, AudioClip> _audioCache = new Dictionary<string, AudioClip>();
    private Dictionary<string, AsyncOperationHandle<AudioClip>> _audioHandles = new Dictionary<string, AsyncOperationHandle<AudioClip>>();
    private bool _isDestroyed;

    // 【优化 2：简单的对象池】彻底消除 new GameObject 和 Destroy 带来的 GC
    private List<AudioSource> _sePool = new List<AudioSource>();
    private readonly Dictionary<AudioSource, ClipLoopHandle> clipLoops = new(); // 直接切片循环独占池槽，不以素材名称共享所有权。
    private int _initPoolSize = 15; // 初始池大小

    // 【优化 3：记录循环音效】直接记录 AudioSource 引用，抛弃复杂的 List<GameObject>
    private Dictionary<string, AudioSource> 循环音效字典 = new Dictionary<string, AudioSource>();

    // 版本号可取消同一帧内发出的播放请求。
    private readonly Dictionary<string, long> audioStopVersions = new Dictionary<string, long>();
    private long playbackVersion; // 全部音效的取消版本；BGM 由 musicVersion 独立取消。
    private long musicVersion;
    private bool isSceneTransitioning;

    private Selectable[] controls = new Selectable[64];
    private Selectable[] previous = new Selectable[64];
    private int previousCount;

    private void Update()
    {
        // 在 EventSystem 处理输入前只检查启用列表中变化的位置，兼容同帧等量替换与对象池复用。
        int count = Selectable.allSelectableCount;
        if (count > controls.Length)
        {
            controls = new Selectable[count * 2];
            previous = new Selectable[controls.Length];
        }
        count = Selectable.AllSelectablesNoAlloc(controls);
        for (int i = 0; i < count; i++)
        {
            var item = controls[i];
            if (ReferenceEquals(item, previous[i])) continue;
            previous[i] = item;
            if ((item is Button || item is Toggle) && !item.TryGetComponent<ButtonSound>(out _) &&
                !item.TryGetComponent<CustomAdvancedButton>(out _))
                item.gameObject.AddComponent<ButtonSound>();
        }
        if (previousCount > count)
        {
            System.Array.Clear(previous, count, previousCount - count);
            System.Array.Clear(controls, count, previousCount - count);
        }
        previousCount = count;
    }

    /// <summary>音效池直接使用音源音量，应用设置时同步已开始的音效，避免静音后仍有尾音。</summary>
    internal void ApplySoundVolume(float volume)
    {
        foreach (var source in _sePool)
            if (source != null) source.volume = volume;
    }

    public void 初始化()
    {
        // 初始化 BGM
        bgmAudioSource = gameObject.AddComponent<AudioSource>();
        bgmAudioSource.loop = true;
        bgmAudioSource.playOnAwake = false;
        
        // 初始化 SE 对象池
        seAudioSourcePool = new GameObject("SE音效池");
        seAudioSourcePool.transform.SetParent(transform);
        
        for (int i = 0; i < _initPoolSize; i++)
        {
            CreateNewAudioSourceToPool(i);
        }
    }

    /// <summary>
    /// 从对象池获取一个空闲的 AudioSource
    /// </summary>
    private AudioSource GetAvailableSESource()
    {
        foreach (var source in _sePool)
        {
            // 独占循环即使暂时未发声也不能被其他音效抢占，必须先释放句柄。
            if (!source.isPlaying && !clipLoops.ContainsKey(source))
                return source;
        }
        
        // 如果池子不够用，动态扩容
        return CreateNewAudioSourceToPool(_sePool.Count);
    }

    private AudioSource CreateNewAudioSourceToPool(int index)
    {
        GameObject go = new GameObject($"SE_Source_{index}");
        go.transform.SetParent(seAudioSourcePool.transform);
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        _sePool.Add(source);
        return source;
    }

    #region 公开播放接口

    public void PlayAudio(AudioCueType audioCueType, int loop = -1)
    {
        string audioName = audioConfig.GetAudioPath(audioCueType);
        播放音效(audioName, loop);
    }

    public void 播放音乐(string audioName)
    {
        加载并播放(audioName, true, false);
    }

    /// <summary>场景配乐沿用剧情地址。空配置保留当前播放或静音，同一素材保持播放进度。</summary>
    internal void ApplySceneMusic(string address)
    {
        if (!string.IsNullOrWhiteSpace(address))
            加载并播放(address.Trim(), true, false, keepSameClip: true);
    }

    public void 播放按键音(string audioname)
    {
        播放音效(audioname);
    }

    /// <summary>播放音效；1 为循环，0 为结束循环后播完当前一遍（未开始时只播一次），其余值为单次。</summary>
    public void 播放音效(string audioName, int loop = -1)
    {
        if (_isDestroyed || isSceneTransitioning || string.IsNullOrWhiteSpace(audioName)) return;
        if (loop == 0) // 停止循环，但让当前这遍播放完
        {
            // 循环音效可能尚在异步加载，先取消旧请求再决定播放当前这一遍。
            audioStopVersions.TryGetValue(audioName, out long version);
            audioStopVersions[audioName] = version + 1;
            if (循环音效字典.ContainsKey(audioName))
                停止循环让其播放完(audioName);
            else
                加载并播放(audioName, false, false);
        }
        else if (loop == 1) // 循环播放
        {
            加载并播放(audioName, false, true);
        }
        else // 播放一次 (默认)
        {
            加载并播放(audioName, false, false);
        }
    }

    #endregion

    #region 核心加载与播放逻辑

    /// <summary>
    /// 加载音频，并拦截已停止或已过期的播放请求。
    /// </summary>
    private void 加载并播放(string audioName, bool isBGM, bool isLoopSE, bool keepSameClip = false)
    {
        if (_isDestroyed || isSceneTransitioning || string.IsNullOrWhiteSpace(audioName)) return;

        long requestVersion = playbackVersion;
        audioStopVersions.TryGetValue(audioName, out long stopVersion);
        long requestMusicVersion = isBGM ? ++musicVersion : musicVersion;

        // 加载完毕后的实际执行逻辑 (闭包回调)
        System.Action<AudioClip> onReadyToPlay = (clip) =>
        {
            if (_isDestroyed || isSceneTransitioning || (!isBGM && requestVersion != playbackVersion)) return;
            audioStopVersions.TryGetValue(audioName, out long currentStopVersion);
            if (!isBGM && currentStopVersion != stopVersion) return;
            if (isBGM && requestMusicVersion != musicVersion) return;

            if (isBGM)
            {
                if (keepSameClip && bgmAudioSource.clip == clip && bgmAudioSource.isPlaying) return;
                bgmAudioSource.Stop();
                bgmAudioSource.clip = clip;
                bgmAudioSource.volume = BGM音量;
                bgmAudioSource.Play();
            }
            else
            {
                // 替换已播放的同名循环，不取消排在当前加载回调之后的播放请求。
                if (isLoopSE) StopActiveSound(audioName);

                // 从对象池取出一个组件播放
                AudioSource seSource = GetAvailableSESource();
                seSource.clip = clip;
                seSource.volume = SE音量;
                seSource.loop = isLoopSE;
                seSource.Play();

                if (isLoopSE) 循环音效字典[audioName] = seSource;
                
                // 注意：播放单次 SE 再也不需要开启协程去等待它播放完毕然后清理了！
                // 单次音效播完自动成为空闲源；独占循环必须显式释放句柄。
            }
        };

        // 编辑器按路径加载，Build 使用 Addressables。
        LoadAudioClipAsync(audioName, onReadyToPlay);
    }


    private void LoadAudioClipAsync(string audioName, System.Action<AudioClip> onComplete)
    {
        if (_isDestroyed) return;

        if (_audioCache.TryGetValue(audioName, out AudioClip cachedClip) && cachedClip != null)
        {
            onComplete?.Invoke(cachedClip);
            return;
        }

#if UNITY_EDITOR
        if (!useAddressablesInEditor)
        {
            string assetPath = audioName.Replace('\\', '/');
            if (!assetPath.StartsWith("Assets/", System.StringComparison.OrdinalIgnoreCase))
                assetPath = "Assets/SOUND/" + assetPath;

            AudioClip clip = null;
            if (Path.HasExtension(assetPath))
            {
                clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            }
            else
            {
                foreach (string extension in new[] { ".wav", ".mp3", ".ogg" })
                {
                    clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath + extension);
                    if (clip != null) break;
                }
            }

            if (clip == null)
            {
                Debug.LogWarning($"[AudioManager] 无法通过资源路径加载音频: {assetPath}");
                return;
            }

            _audioCache[audioName] = clip;
            onComplete?.Invoke(clip);
            return;
        }
#endif
        // 同一音频加载期间复用句柄，避免重复增加 Addressables 引用计数。
        if (_audioHandles.TryGetValue(audioName, out var handle))
        {
            handle.Completed += h =>
            {
                if (!_isDestroyed && h.Status == AsyncOperationStatus.Succeeded)
                    onComplete?.Invoke(h.Result);
            };
            return;
        }

        var newHandle = Addressables.LoadAssetAsync<AudioClip>(audioName);
        _audioHandles[audioName] = newHandle;
        
        newHandle.Completed += h =>
        {
            if (_isDestroyed) return;

            if (h.Status == AsyncOperationStatus.Succeeded)
            {
                _audioCache[audioName] = h.Result;
                onComplete?.Invoke(h.Result);
            }
            else
            {
                Debug.LogError($"[AudioManager] Addressables 音频加载失败：{audioName}。" +
                    $"请检查发布包的 StreamingAssets/aa 及音频地址。原因：{h.OperationException}");
                _audioHandles.Remove(audioName);
                Addressables.Release(h);
            }
        };
    }


    #endregion

    #region 停止与控制逻辑

    private void 停止循环让其播放完(string audioName)
    {
        if (循环音效字典.TryGetValue(audioName, out AudioSource source))
        {
            if (source != null && source.isPlaying)
            {
                // 直接取消循环即可，对象池会自动在它播完后将其回收，不再需要开启等待协程！
                source.loop = false; 
            }
            循环音效字典.Remove(audioName);
        }
    }

    /// <summary>立即停止指定音效的全部实例，并取消该名称待加载的音效请求；不影响BGM。</summary>
    public void 停止音效(string audioName)
    {
        if (string.IsNullOrWhiteSpace(audioName)) return;
        audioStopVersions.TryGetValue(audioName, out long version);
        audioStopVersions[audioName] = version + 1;

        StopActiveSound(audioName);
    }

    private void StopActiveSound(string audioName)
    {
        if (循环音效字典.TryGetValue(audioName, out AudioSource loopSource))
        {
            if (loopSource != null)
            {
                loopSource.Stop();
                loopSource.loop = false;
                loopSource.clip = null;
            }
            循环音效字典.Remove(audioName);
        }

        if (_audioCache.TryGetValue(audioName, out AudioClip targetClip) && targetClip != null)
        {
            foreach (var source in _sePool)
            {
                if (source.isPlaying && source.clip == targetClip)
                {
                    source.Stop();
                    source.loop = false;
                    source.clip = null; // 释放池内引用
                }
            }
        }
    }

    /// <summary>停止全部音效，并取消尚未完成的播放请求。</summary>
    public void StopAll()
    {
        playbackVersion++;

        foreach (var source in _sePool)
        {
            if (source != null)
            {
                source.Stop();
                source.loop = false;
                source.clip = null;
            }
        }
        循环音效字典.Clear();
        foreach (var handle in clipLoops.Values) handle.Invalidate();
        clipLoops.Clear();
    }

    /// <summary>停止背景音乐，并取消待加载的音乐请求。</summary>
    public void 停止音乐()
    {
        musicVersion++;
        if (bgmAudioSource != null)
        { 
            bgmAudioSource.Stop();
            bgmAudioSource.clip = null;
        }
    }

    /// <summary>清理旧音效及待加载音乐，可保留已经在播的常驻音源。</summary>
    internal void CloseAudio(bool keepMusic)
    {
        StopAll();
        if (keepMusic) musicVersion++;
        else 停止音乐();
    }

    /// <summary>锁住旧场景的播放请求，仅剧情交接时保留在播音乐。</summary>
    public void BeginSceneTransition() => BeginSceneTransition(false);

    internal void BeginSceneTransition(bool keepMusic)
    {
        if (isSceneTransitioning) return;
        isSceneTransitioning = true;
        CloseAudio(keepMusic);
        SceneManager.sceneLoaded += OnTransitionSceneLoaded;
    }

    /// <summary>结束转场音频锁定；加载失败时也需调用。</summary>
    public void EndSceneTransition()
    {
        SceneManager.sceneLoaded -= OnTransitionSceneLoaded;
        isSceneTransitioning = false;
    }

    private void OnTransitionSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 在新场景 Start 前恢复播放，避免拦截开始菜单的音乐。
        EndSceneTransition();
    }

    #endregion

    private void OnDestroy()
    {
        _isDestroyed = true;
        StopAll();
        停止音乐();
        EndSceneTransition();
        // 包括尚未完成的加载，每个句柄只释放一次。
        foreach (var kvp in _audioHandles)
        {
            if (kvp.Value.IsValid())
            {
                Addressables.Release(kvp.Value);
            }
        }
        _audioHandles.Clear();
        _audioCache.Clear();
        _sePool.Clear();
        循环音效字典.Clear();
    }


    /// <summary>
    /// 直接传入 AudioClip 播放音效 (已整合进对象池，0 GC)
    /// </summary>
    /// <param name="clip">要播放的音频切片</param>
    public void PlayClip(AudioClip clip)
    {
        if (_isDestroyed || isSceneTransitioning || clip == null) return;

        // 直接从我们写好的对象池中取出一个空闲的 AudioSource
        AudioSource seSource = GetAvailableSESource();
        
        seSource.clip = clip;
        seSource.volume = SE音量;
        seSource.loop = false;
        seSource.Play();
    }

    /// <summary>直接切片循环的独占句柄；停止只释放自身播放，全局停止后的旧句柄不能影响已复用池槽。</summary>
    public sealed class ClipLoopHandle
    {
        internal AudioSource Source;
        private AudioManager owner;

        internal ClipLoopHandle(AudioManager manager, AudioSource source) { owner = manager; Source = source; }

        /// <summary>立即停止本句柄的循环，不补播尾音；可重复调用。</summary>
        public void Stop()
        {
            if (owner != null) owner.StopClipLoop(this);
            Invalidate();
        }

        internal void Invalidate() { owner = null; Source = null; }
    }

    /// <summary>循环播放已加载切片；调用方持有句柄并在移动结束时停止，切场景和StopAll统一取消。</summary>
    public ClipLoopHandle PlayClipLoop(AudioClip clip)
    {
        if (_isDestroyed || isSceneTransitioning || clip == null) return null;
        var source = GetAvailableSESource();
        var handle = new ClipLoopHandle(this, source);
        clipLoops.Add(source, handle);
        source.clip = clip;
        source.volume = SE音量;
        source.loop = true;
        source.Play();
        return handle;
    }

    private void StopClipLoop(ClipLoopHandle handle)
    {
        var source = handle.Source;
        if (source == null || !clipLoops.TryGetValue(source, out var current) || !ReferenceEquals(current, handle)) return;
        source.Stop();
        source.loop = false;
        source.clip = null;
        clipLoops.Remove(source);
    }
}
